using System.Security.Cryptography;
using System.Text.RegularExpressions;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using Sae.Screening.Core;
using Sae.Screening.Core.Documents;
using YamlDotNet.Serialization;

namespace Sae.Screening.Compliance;

public sealed record Criterion(string Id, string Text, IReadOnlyList<string> Keywords);

/// <summary>Annexure A, the exclusion list (ADR-27), versioned by file name plus content hash.</summary>
public sealed record Annexure(string Name, string Version, IReadOnlyList<Criterion> Criteria, bool IsFallback = false);

/// <summary>
/// Reads Annexure A from the SharePoint folder: YAML (structured), Word, PDF or text. Word, PDF and text are split
/// into criteria, one per numbered item, bullet or table row. The version is the file name plus a content hash, so
/// every check records exactly which list it used, even when nobody bumps a version number.
/// </summary>
public static partial class AnnexureLoader
{
    [GeneratedRegex(@"^\s*(?:\(?[0-9]{1,3}(?:\.[0-9]{1,3})*[.)]|\(?[a-z][.)]|[-*•])\s+(.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex Item();

    public static string Version(string fileName, byte[] content) =>
        $"{fileName} sha256:{Convert.ToHexStringLower(SHA256.HashData(content))[..12]}";

    public static Annexure Load(byte[] content, string fileName)
    {
        var name = fileName.Split('/').Last();
        var lower = name.ToLowerInvariant();
        if (lower.EndsWith(".yaml") || lower.EndsWith(".yml"))
        {
            var data = Resources.FromYaml<AnnexureYaml>(System.Text.Encoding.UTF8.GetString(content)) ?? new AnnexureYaml();
            var criteria = data.Criteria.Select((c, i) => new Criterion(c.Id ?? $"A{i + 1}", c.Text, c.Keywords)).ToList();
            return new Annexure(string.IsNullOrEmpty(data.Name) ? name : data.Name,
                                string.IsNullOrEmpty(data.Version) ? Version(name, content) : data.Version, criteria);
        }
        IReadOnlyList<string> lines = lower.EndsWith(".docx") ? DocxLines(content)
            : lower.EndsWith(".pdf") ? TextExtract.PdfPages(content).SelectMany(p => p.Split('\n')).ToList()
            : System.Text.Encoding.UTF8.GetString(content).Split('\n');
        return new Annexure(name, Version(name, content), LinesToCriteria(lines));
    }

    public static Annexure Fallback(ComplianceRules rules)
    {
        var fb = rules.AnnexureA.Fallback;
        return new Annexure(fb.Name, fb.Version,
            fb.Criteria.Select((c, i) => new Criterion(c.Id ?? $"F{i + 1}", c.Text, c.Keywords)).ToList(), IsFallback: true);
    }

    public static IReadOnlyList<Criterion> LinesToCriteria(IEnumerable<string> lines)
    {
        var all = lines.ToList();
        var items = new List<string>();
        foreach (var raw in all)
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            var m = Item().Match(line);
            if (m.Success) items.Add(m.Groups[1].Value.Trim());
            else if (items.Count > 0 && !line.EndsWith(':') && line.Length > 3 && char.IsLower(line[0]))
                items[^1] += " " + line; // continuation of the previous item
        }
        if (items.Count == 0) items = all.Select(x => x.Trim()).Where(x => x.Length > 12).ToList();
        return items.Select((t, i) => new Criterion($"A{i + 1}", t, [])).ToList();
    }

    private static List<string> DocxLines(byte[] content)
    {
        using var doc = WordprocessingDocument.Open(new MemoryStream(content), false);
        var body = doc.MainDocumentPart?.Document?.Body;
        var lines = new List<string>();
        if (body is null) return lines;
        foreach (var p in body.Elements<Paragraph>())
        {
            var text = p.InnerText.Trim();
            if (text.Length == 0) continue;
            var style = p.ParagraphProperties?.ParagraphStyleId?.Val?.Value ?? "";
            var isList = style.Contains("List", StringComparison.OrdinalIgnoreCase) || p.ParagraphProperties?.NumberingProperties != null;
            lines.Add(isList && !Item().IsMatch(text) ? "- " + text : text);
        }
        foreach (var table in body.Elements<Table>())
            foreach (var row in table.Elements<TableRow>().Skip(1)) // first row is the header
            {
                var cells = row.Elements<TableCell>().Select(c => c.InnerText.Trim()).Where(c => c.Length > 0).Distinct().ToList();
                if (cells.Count > 0) lines.Add("- " + string.Join(": ", cells));
            }
        return lines;
    }

    private sealed class AnnexureYaml
    {
        [YamlMember(Alias = "name")] public string Name { get; set; } = "";
        [YamlMember(Alias = "version")] public string Version { get; set; } = "";
        [YamlMember(Alias = "criteria")] public List<CriterionYaml> Criteria { get; set; } = [];
    }
}
