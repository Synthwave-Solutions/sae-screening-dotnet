using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;

namespace Sae.Screening.Core.Documents;

/// <summary>A small Word writer for the plan, the check document, the findings and the report (OpenXML, no Office).</summary>
public sealed class DocxBuilder
{
    private readonly List<OpenXmlElement> _body = [];

    public DocxBuilder Title(string text) => Add(Para(text, bold: true, sizeHalfPts: 36));
    public DocxBuilder Heading(string text, int level = 1) => Add(Para(text, bold: true, sizeHalfPts: level == 1 ? 28 : 24, spaceBefore: 240));
    public DocxBuilder Paragraph(string text, bool bold = false) => Add(Para(text, bold));
    public DocxBuilder Bullet(string text) => Add(Para("• " + text));

    public DocxBuilder Table(IReadOnlyList<string> header, IEnumerable<IReadOnlyList<string?>> rows)
    {
        var table = new Table(new TableProperties(
            new TableBorders(
                new TopBorder { Val = BorderValues.Single, Size = 4 }, new BottomBorder { Val = BorderValues.Single, Size = 4 },
                new LeftBorder { Val = BorderValues.Single, Size = 4 }, new RightBorder { Val = BorderValues.Single, Size = 4 },
                new InsideHorizontalBorder { Val = BorderValues.Single, Size = 4 }, new InsideVerticalBorder { Val = BorderValues.Single, Size = 4 }),
            new TableWidth { Type = TableWidthUnitValues.Pct, Width = "5000" }));
        table.Append(Row(header, bold: true));
        foreach (var r in rows) table.Append(Row(r));
        _body.Add(table);
        _body.Add(new Paragraph());
        return this;
    }

    public byte[] ToBytes()
    {
        using var ms = new MemoryStream();
        using (var doc = WordprocessingDocument.Create(ms, WordprocessingDocumentType.Document))
        {
            var main = doc.AddMainDocumentPart();
            main.Document = new Document(new Body(_body.Select(e => e.CloneNode(true))));
            main.Document.Save();
        }
        return ms.ToArray();
    }

    /// <summary>Append a section to an existing document (the EXCO decision on the saved check document).</summary>
    public static byte[] Append(byte[] docx, Action<DocxBuilder> build)
    {
        var extra = new DocxBuilder();
        build(extra);
        using var ms = new MemoryStream();
        ms.Write(docx);
        using (var doc = WordprocessingDocument.Open(ms, true))
        {
            var body = doc.MainDocumentPart!.Document!.Body!;
            foreach (var e in extra._body) body.Append(e.CloneNode(true));
            doc.MainDocumentPart.Document.Save();
        }
        return ms.ToArray();
    }

    private DocxBuilder Add(OpenXmlElement e) { _body.Add(e); return this; }

    private static Paragraph Para(string text, bool bold = false, int sizeHalfPts = 20, int spaceBefore = 0)
    {
        var props = new RunProperties(new FontSize { Val = sizeHalfPts.ToString() });
        if (bold) props.Append(new Bold());
        var p = new Paragraph(new Run(props, new Text(text) { Space = SpaceProcessingModeValues.Preserve }));
        if (spaceBefore > 0) p.PrependChild(new ParagraphProperties(new SpacingBetweenLines { Before = spaceBefore.ToString() }));
        return p;
    }

    private static TableRow Row(IEnumerable<string?> cells, bool bold = false) =>
        new(cells.Select(c => new TableCell(Para(c ?? "", bold))));
}

/// <summary>Plain text from the documents the agents read: Word, PDF, text, Markdown, CSV, JSON, YAML.</summary>
public static class TextExtract
{
    private static readonly string[] TextTypes = [".txt", ".md", ".csv", ".json", ".yaml", ".yml", ".kml", ".xml", ".html"];

    public static string ToText(byte[] content, string fileName, int limit = 60_000)
    {
        var name = fileName.ToLowerInvariant();
        string text;
        if (name.EndsWith(".docx"))
        {
            using var doc = WordprocessingDocument.Open(new MemoryStream(content), false);
            var body = doc.MainDocumentPart?.Document?.Body;
            var parts = new List<string>();
            if (body != null)
            {
                foreach (var el in body.Elements())
                {
                    if (el is Paragraph p && !string.IsNullOrWhiteSpace(p.InnerText)) parts.Add(p.InnerText);
                    else if (el is Table t)
                        parts.AddRange(t.Elements<TableRow>().Select(r => string.Join(" | ", r.Elements<TableCell>().Select(c => c.InnerText.Trim()))));
                }
            }
            text = string.Join("\n", parts);
        }
        else if (name.EndsWith(".pdf"))
        {
            using var pdf = UglyToad.PdfPig.PdfDocument.Open(content);
            text = string.Join("\n\n", pdf.GetPages().Select(pg => $"[page {pg.Number}]\n{pg.Text}"));
        }
        else if (TextTypes.Any(name.EndsWith)) text = System.Text.Encoding.UTF8.GetString(content);
        else return $"[{fileName}: this file type cannot be read as text]";
        return text.Length <= limit ? text : text[..limit] + $"\n[... truncated at {limit} characters]";
    }

    /// <summary>Pages of a PDF, one string per page (SearchWorks report, DFFE report).</summary>
    public static IReadOnlyList<string> PdfPages(byte[] content)
    {
        using var pdf = UglyToad.PdfPig.PdfDocument.Open(content);
        return pdf.GetPages().Select(p => p.Text).ToList();
    }
}
