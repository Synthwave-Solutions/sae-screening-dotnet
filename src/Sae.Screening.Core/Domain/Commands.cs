using System.Text.RegularExpressions;

namespace Sae.Screening.Core.Domain;

/// <summary>
/// Turn a Monday comment or a Slack reply into an answer for what the workflow waits on. Simple rules: predictable,
/// testable, visible to the team. Negation is handled ("I would not approve this" is a no), a question or a hold
/// ("let me check first") is not a decision, and the agent's own comments are never answers (see <see cref="AgentText"/>).
/// EXCO (ADR-35): any clear okay is an exception; a clear no closes; anything else keeps the screening waiting.
/// </summary>
public static partial class Commands
{
    private const string Neg = @"(?:not|never|don'?t|do\s+not|shouldn'?t|should\s+not|won'?t|will\s+not|wouldn'?t|would\s+not|cannot|can'?t|no\s+longer)";
    private const string Yes = @"(?:approve[sd]?|proceed|ok(?:ay)?|fine|go\s*-?\s*ahead|continue|happy|agree[sd]?|accept(?:ed)?|compliant)";

    // Positive phrases that contain a negative word: neutralised before the no-check.
    [GeneratedRegex(@"\bno\s+(?:problem|problems|objection|objections|issue|issues|concern|concerns|worries)\b|\bnot\s+a\s+no[\s-]*go\b|\bno\s+reason\s+not\s+to\b", RegexOptions.IgnoreCase)]
    private static partial Regex PositiveNegatives();

    [GeneratedRegex(@"\b" + Neg + @"\b(?:\W+\w+){0,3}?\W+" + Yes + @"\b", RegexOptions.IgnoreCase)]
    private static partial Regex NegatedYes();

    [GeneratedRegex(@"\b(?:not\s+compliant|non[\s-]*compliant|no[\s-]*go|reject(?:ed)?|declined?|exclude\s+it|issue\s+stands|refuse[sd]?)\b|:-1:|:thumbsdown:|👎", RegexOptions.IgnoreCase)]
    private static partial Regex ExplicitNo();

    [GeneratedRegex(@"^\W*(?:no|nope|nee)\W*$|^\W*no\W*[,.;!]", RegexOptions.IgnoreCase)]
    private static partial Regex BareNo();

    [GeneratedRegex(@"\b(?:hold\s+on|wait|let\s+me\s+check|checking|check\s+with|will\s+revert|get\s+back|not\s+yet|before\s+we\s+decide|first\s+discuss|tbc|to\s+be\s+confirmed)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Hold();

    [GeneratedRegex(@"xco\s*:\s*exception|\b" + Yes + @"\b|:\+1:|:thumbsup:|:white_check_mark:|👍|✅|\byes\b", RegexOptions.IgnoreCase)]
    private static partial Regex Ok();

    [GeneratedRegex(@"xco\s*:\s*not\s+compliant", RegexOptions.IgnoreCase)]
    private static partial Regex XcoNo();

    [GeneratedRegex(@"\b(?:updated|added|done|uploaded|completed|filled)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Updated();

    /// <summary>"exception", "not_compliant", or null when the text is not a decision.</summary>
    public static string? ParseExco(string? text)
    {
        var t = (text ?? "").Trim();
        if (t.Length == 0 || AgentText.IsAgent(t)) return null;
        if (XcoNo().IsMatch(t)) return "not_compliant";
        if (t.EndsWith('?')) return null; // a question back to the team is never a decision
        var cleaned = PositiveNegatives().Replace(t, " ok ");
        if (ExplicitNo().IsMatch(cleaned) || BareNo().IsMatch(cleaned)) return "not_compliant";
        if (NegatedYes().IsMatch(cleaned))
            return Hold().IsMatch(cleaned) ? null : "not_compliant"; // "don't approve yet, checking" is a hold, not a no
        if (Hold().IsMatch(cleaned)) return null;
        return Ok().IsMatch(cleaned) ? "exception" : null;
    }

    /// <summary>The plan: approved only by a clear, un-negated approval; anything else is feedback for a new version.</summary>
    public static PlanAnswer ParsePlan(string text)
    {
        var t = text.Trim();
        var approved = !AgentText.IsAgent(t) && !t.EndsWith('?') && !NegatedYes().IsMatch(t) && !Hold().IsMatch(t)
                       && Regex.IsMatch(t, @"\b(?:approved?|go\s*-?\s*ahead)\b", RegexOptions.IgnoreCase);
        return new PlanAnswer(approved, approved ? "" : t);
    }

    public static bool ParseMissingInfo(string text) =>
        !AgentText.IsAgent(text) && Updated().IsMatch(text) && !Regex.IsMatch(text, @"\bnot\b[^.]*\b(?:updated|added|done|yet)\b", RegexOptions.IgnoreCase);
}

public sealed record PlanAnswer(bool Approved, string Feedback);

/// <summary>
/// Every comment the agent posts carries this marker, so a Monday webhook for the agent's own comment is never read
/// as a person's answer (the agent's text contains words like "approved" and "updated").
/// </summary>
public static class AgentText
{
    public const string Marker = "[Screening agent]";
    public static string Sign(string body) => body.StartsWith(Marker) ? body : $"{Marker} {body}";
    public static bool IsAgent(string? body) => (body ?? "").TrimStart().StartsWith(Marker, StringComparison.Ordinal);
}
