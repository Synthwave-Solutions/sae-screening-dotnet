using System.Text.RegularExpressions;

namespace Sae.Screening.Core.Domain;

/// <summary>
/// POPIA (ADR-40): personal data stays in the check document. Everything that leaves it is redacted:
/// South African ID numbers (13 digits, Luhn-valid, also written with spaces or hyphens), passport numbers, emails
/// and phone numbers in the usual South African formats. Company registration numbers (YYYY/NNNNNN/NN) stay.
/// </summary>
public static partial class Privacy
{
    [GeneratedRegex(@"(?<![\d/])(\d{6})[\s-]?(\d{4})[\s-]?(\d{3})(?![\d/])")] private static partial Regex SaId();
    [GeneratedRegex(@"(passport\s*(?:no\.?|number)?\s*[:#]?\s*)([A-Z0-9]{6,10})", RegexOptions.IgnoreCase)] private static partial Regex Passport();
    [GeneratedRegex(@"[\w.+-]+@[\w-]+\.[\w.-]+")] private static partial Regex Email();
    // +27, 27 or 0, then nine digits with optional spaces, dots, hyphens, brackets and "(0)"
    [GeneratedRegex(@"(?<![\w/])(?:\+?27\s*(?:\(0\))?|\(?0)(?:[\s.\-()]*\d){9}(?![\w/])")] private static partial Regex Phone();

    public static bool LuhnOk(string digits)
    {
        var total = 0;
        for (var i = 0; i < digits.Length; i++)
        {
            var n = digits[digits.Length - 1 - i] - '0';
            if (i % 2 == 1) { n *= 2; if (n > 9) n -= 9; }
            total += n;
        }
        return total % 10 == 0;
    }

    public static string Redact(string? text)
    {
        if (string.IsNullOrEmpty(text)) return text ?? "";
        text = SaId().Replace(text, m => LuhnOk(m.Groups[1].Value + m.Groups[2].Value + m.Groups[3].Value) ? "[ID number]" : m.Value);
        text = Passport().Replace(text, m => m.Groups[1].Value + "[passport number]");
        text = Email().Replace(text, "[email]");
        return Phone().Replace(text, "[phone]");
    }
}
