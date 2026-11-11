using System.Text.RegularExpressions;

namespace Sae.Screening.Core.Domain;

/// <summary>
/// Turn a Monday comment or a Slack reply into an answer for what the workflow waits on. Simple keyword rules:
/// predictable, testable, visible to the team. EXCO (ADR-35): any sign of an okay is enough; a clear no closes;
/// a question or remark does not resume the run.
/// </summary>
public static partial class Commands
{
    [GeneratedRegex(@"(xco\s*:\s*not\s+compliant|\bnot\s+compliant\b|\bnon[- ]compliant\b|\bdo\s+not\s+proceed\b|\bdon'?t\s+proceed\b|^\s*no\b|\bnot\s+ok(ay)?\b|\bnot\s+happy\b|\bdeclined?\b|\breject(ed)?\b|\bno[- ]go\b|\bexclude\s+it\b|\bcannot\s+proceed\b|\bcan'?t\s+proceed\b|\bnot\s+approved\b|:-1:|\uD83D\uDC4E)", RegexOptions.IgnoreCase)]
    private static partial Regex No();

    [GeneratedRegex(@"(xco\s*:\s*exception|\bapproved?\b|\bgo\s+ahead\b|\bgo-ahead\b|\bproceed\b|\bhappy\s+to\b|\bok(ay)?\b|\bfine\b|\byes\b|\bagreed?\b|\bexception\s+(granted|approved)\b|\bcontinue\b|:\+1:|:thumbsup:|:white_check_mark:|\uD83D\uDC4D|✅)", RegexOptions.IgnoreCase)]
    private static partial Regex Ok();

    [GeneratedRegex(@"\b(approved?|go ahead|go-ahead)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Approve();

    [GeneratedRegex(@"\b(updated|added|done)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Updated();

    /// <summary>"exception", "not_compliant", or null when the text is not a decision.</summary>
    public static string? ParseExco(string? text)
    {
        var t = (text ?? "").Trim();
        if (t.Length == 0) return null;
        if (No().IsMatch(t)) return "not_compliant";
        if (t.EndsWith('?') && !Regex.IsMatch(t, @"\b(approved?|go ahead|proceed)\b", RegexOptions.IgnoreCase)) return null;
        return Ok().IsMatch(t) ? "exception" : null;
    }

    public static PlanAnswer ParsePlan(string text) =>
        Approve().IsMatch(text) ? new PlanAnswer(true, "") : new PlanAnswer(false, text.Trim());

    public static bool ParseMissingInfo(string text) => Updated().IsMatch(text);
}

public sealed record PlanAnswer(bool Approved, string Feedback);
