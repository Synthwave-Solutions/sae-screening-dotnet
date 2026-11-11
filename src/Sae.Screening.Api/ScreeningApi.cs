using System.Text.Json;
using Sae.Screening.Compliance;
using Sae.Screening.Core.Config;
using Sae.Screening.Core.Domain;
using Sae.Screening.Core.Ports;
using Sae.Screening.Workflow;

namespace Sae.Screening.Api;

/// <summary>Runs work after the webhook has answered (Monday and Slack expect a reply within seconds).</summary>
public interface IWorkQueue { void Enqueue(Func<CancellationToken, Task> work); }

public sealed class InlineQueue : IWorkQueue
{
    public List<Task> Pending { get; } = [];
    public void Enqueue(Func<CancellationToken, Task> work) => Pending.Add(work(CancellationToken.None));
    public Task DrainAsync() => Task.WhenAll(Pending);
}

/// <summary>
/// The webhook and job logic, without HTTP, so it is testable: Monday starts and answers, Slack decides EXCO
/// flags (ADR-33, ADR-35, ADR-54), the polling fallback, monitoring (ADR-39) and SearchWorks alerts.
/// </summary>
public sealed class ScreeningApi(ScreeningRunner runner, Sae.Screening.Core.Ports.Connectors c, ScreeningOptions options, ComplianceService compliance, IWorkQueue queue)
{
    public async Task<object> MondayEventAsync(JsonElement body, CancellationToken ct = default)
    {
        if (body.TryGetProperty("challenge", out var ch)) return new { challenge = ch.GetString() };
        if (!body.TryGetProperty("event", out var ev)) return new { ignored = "no event" };
        var itemId = Str(ev, "pulseId") ?? Str(ev, "itemId") ?? "";
        var kind = Str(ev, "type");
        if (itemId.Length == 0) return new { ignored = "no item" };

        if (kind is "create_pulse" or "create_item")
        {
            var board = Str(ev, "boardId") ?? "";
            queue.Enqueue(t => runner.StartAsync(itemId, board, t));
            return new { started = itemId };
        }
        if (kind == "create_update")
        {
            var status = await runner.StatusAsync(itemId, ct);
            var text = Str(ev, "textBody") ?? Str(ev, "body") ?? "";
            var answer = status?.WaitingFor switch
            {
                Waits.PlanApproval => Commands.ParsePlan(text) is var p ? new HumanAnswer(Waits.PlanApproval, p.Approved, p.Feedback) : null,
                Waits.MissingInfo => Commands.ParseMissingInfo(text) ? new HumanAnswer(Waits.MissingInfo) : null,
                Waits.XcoDecision => Commands.ParseExco(text) is { } d
                    ? new HumanAnswer(Waits.XcoDecision, Decision: d, By: Str(ev, "userId") ?? "", At: Now(), Grounds: text.Trim(), Channel: "monday")
                    : null,
                _ => null,
            };
            if (answer is null) return new { ignored = "comment does not answer a pending question", waiting_for = status?.WaitingFor };
            queue.Enqueue(t => runner.ResumeAsync(itemId, answer, t));
            return new { resumed = itemId, waiting_for = status!.WaitingFor };
        }
        return new { ignored = kind };
    }

    /// <summary>A Slack message in the EXCO thread as a decision, if it is one and the author may decide.</summary>
    public async Task<HumanAnswer?> ExcoAnswerAsync(string user, string text, string ts, string permalink = "", CancellationToken ct = default)
    {
        if (options.ExcoApprovers.Count > 0 && !options.ExcoApprovers.Contains(user)) return null;
        if (Commands.ParseExco(text) is not { } decision) return null;
        var at = double.TryParse(ts, System.Globalization.CultureInfo.InvariantCulture, out var secs)
            ? DateTimeOffset.FromUnixTimeMilliseconds((long)(secs * 1000)).ToString("yyyy-MM-ddTHH:mm") : Now();
        return new HumanAnswer(Waits.XcoDecision, Decision: decision, By: await c.Slack.UserNameAsync(user, ct), At: at,
                               Grounds: text.Trim(), Channel: "slack", Permalink: permalink);
    }

    public async Task<object> SlackEventAsync(JsonElement body, CancellationToken ct = default)
    {
        if (Str(body, "type") == "url_verification") return new { challenge = Str(body, "challenge") };
        if (!body.TryGetProperty("event", out var ev)) return new { ignored = "no event" };
        string thread, user, text, ts;
        var type = Str(ev, "type");
        if (type == "message" && Str(ev, "thread_ts") is { } tts && Str(ev, "bot_id") is null && Str(ev, "subtype") is null
            && Str(ev, "channel") == options.SlackExcoChannelId)
        {
            (thread, user, text, ts) = (tts, Str(ev, "user") ?? "", Str(ev, "text") ?? "", Str(ev, "ts") ?? "");
        }
        else if (type == "reaction_added" && ev.TryGetProperty("item", out var item) && Str(item, "channel") == options.SlackExcoChannelId)
        {
            var reaction = Str(ev, "reaction") switch
            {
                "+1" or "thumbsup" => ":+1:", "white_check_mark" => ":white_check_mark:", "-1" or "thumbsdown" => ":-1:", _ => null,
            };
            if (reaction is null) return new { ignored = "reaction" };
            (thread, user, text, ts) = (Str(item, "ts") ?? "", Str(ev, "user") ?? "", reaction, Str(ev, "event_ts") ?? "");
        }
        else return new { ignored = type };

        var itemId = await c.Slack.ScreeningForThreadAsync(thread, ct);
        if (itemId is null || (await runner.StatusAsync(itemId, ct))?.WaitingFor != Waits.XcoDecision)
            return new { ignored = "not a pending EXCO thread" };
        if (await ExcoAnswerAsync(user, text, ts, "", ct) is not { } answer)
            return new { ignored = "not a decision, or not an approver" };
        queue.Enqueue(t => runner.ResumeAsync(itemId, answer, t));
        return new { resumed = itemId, decision = answer.Decision };
    }

    /// <summary>Session 3 fallback: every 10 minutes, read the thread of every screening waiting for EXCO.</summary>
    public async Task<object> ExcoPollAsync(CancellationToken ct = default)
    {
        var resumed = new List<string>();
        var waiting = await runner.Index.WaitingAsync(Waits.XcoDecision, ct);
        foreach (var s in waiting.Where(s => s.Detail.Length > 0))
        {
            var replies = await c.Slack.RepliesAsync(s.Detail, ct);
            foreach (var m in replies.Skip(1).Reverse()) // newest first, skip the flag itself
            {
                if (m.BotId is not null) continue;
                if (await ExcoAnswerAsync(m.User ?? "", m.Text, m.Ts, "", ct) is { } answer)
                {
                    await runner.ResumeAsync(s.ItemId, answer, ct);
                    resumed.Add(s.ItemId);
                    break;
                }
            }
        }
        return new { @checked = waiting.Count, resumed };
    }

    /// <summary>ADR-39: opt-in, weekly, stops when the proposal is lost. A new flag goes the same way as in a screening.</summary>
    public async Task<object> MonitoringAsync(CancellationToken ct = default)
    {
        var checkedIds = new List<string>();
        var flagged = new List<string>();
        foreach (var item in await c.Monday.ListItemsAsync(ct))
        {
            if (!MonitoringRules.Wanted(item.Fields)) continue;
            var (path, _) = await c.SharePoint.CreateScreeningFolderAsync(item.Fields.GetValueOrDefault("site_name", ""),
                                                                           item.Fields.GetValueOrDefault("site_id", ""), ct);
            var check = await compliance.RunAsync(item.Fields, path, ct);
            checkedIds.Add(item.Id);
            if (check.Summary.Status != "flag") continue;
            flagged.Add(item.Id);
            await c.Monday.CommentAsync(item.Id, Privacy.Redact($"Monitoring {DateTime.UtcNow:yyyy-MM-dd}: new compliance concern. " +
                                                                $"{check.Summary.Issue}\nDocument: {check.DocUrl}"), Mentions(), ct);
            try { await c.Slack.PostFlagAsync("*Monitoring*\n" + ComplianceDocument.ExcoMessage(item.Fields, check.Summary, check.DocUrl), item.Id, ct); }
            catch (Exception e) when (e is not OperationCanceledException) { /* Monday carries the alert */ }
        }
        return new { @checked = checkedIds, flagged };
    }

    /// <summary>A later alert from SearchWorks on a screened client, if SearchWorks offers it. [confirm]</summary>
    public async Task<object> SearchWorksAlertAsync(JsonElement body, CancellationToken ct = default)
    {
        var reg = (Str(body, "registration") ?? "").Replace(" ", "");
        var matched = new List<string>();
        if (reg.Length == 0) return new { matched };
        foreach (var item in await c.Monday.ListItemsAsync(ct))
        {
            if (item.Fields.GetValueOrDefault("company_registration", "").Replace(" ", "") != reg) continue;
            matched.Add(item.Id);
            var text = Privacy.Redact($"SearchWorks alert ({Str(body, "category") ?? "kyc"}): {Str(body, "summary")} Source: {Str(body, "source") ?? "SearchWorks"}");
            await c.Monday.CommentAsync(item.Id, text, Mentions(), ct);
            try { await c.Slack.PostFlagAsync($"*SearchWorks alert* for {item.Fields.GetValueOrDefault("company_name", "")}\n{text}", item.Id, ct); }
            catch (Exception e) when (e is not OperationCanceledException) { }
        }
        return new { matched };
    }

    private IReadOnlyList<string> Mentions() => options.XcoEscalationUserId is { Length: > 0 } u ? [u] : [];
    private static string Now() => DateTimeOffset.UtcNow.ToString("yyyy-MM-ddTHH:mm");

    private static string? Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v)
            ? v.ValueKind switch { JsonValueKind.String => v.GetString(), JsonValueKind.Number => v.GetRawText(), _ => null }
            : null;
}
