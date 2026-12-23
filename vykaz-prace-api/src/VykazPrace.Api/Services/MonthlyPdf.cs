using System.Globalization;
using MigraDoc.DocumentObjectModel;
using MigraDoc.Rendering;
using MigraDoc.RtfRendering;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;
using System.Text;

namespace VykazPrace.Api;

public static class MonthlyPdf
{
    private static readonly CultureInfo Czech = CultureInfo.GetCultureInfo("cs-CZ");
    private static readonly string[] Months =
        ["leden", "únor", "březen", "duben", "květen", "červen", "červenec", "srpen", "září", "říjen", "listopad", "prosinec"];

    public static IReadOnlyList<ReportRow> AggregateRows(IReadOnlyList<ReportRow> rows) =>
        rows.GroupBy(row => new { row.Date, row.UserId, row.CustomerId, row.Description })
            .Select(group =>
            {
                var first = group.First();
                return new ReportRow(group.Key.Date, group.Key.UserId, group.Key.CustomerId, first.Alias,
                    first.CustomerName, group.Key.Description, group.Sum(row => row.Hours), first.OfficialName);
            })
            .OrderBy(row => row.Date)
            .ThenBy(row => row.Alias, StringComparer.OrdinalIgnoreCase)
            .ThenBy(row => row.Description, StringComparer.Ordinal)
            .ToList();

    public static byte[] Create(string client, string worker, DateOnly month, IReadOnlyList<ReportRow> sourceRows)
    {
        EmbedCompleteFonts();
        var renderer = new PdfDocumentRenderer { Document = CreateDocument(client, worker, month, sourceRows, true) };
        renderer.RenderDocument();
        using var output = new MemoryStream();
        renderer.PdfDocument.Save(output, false);
        return output.ToArray();
    }

    public static byte[] CreateRtf(string client, string worker, DateOnly month, IReadOnlyList<ReportRow> sourceRows)
    {
        using var output = new MemoryStream();
        new RtfDocumentRenderer().Render(CreateDocument(client, worker, month, sourceRows), output, false, null!);
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var rendererEncoding = Encoding.GetEncoding(1252, EncoderFallback.ExceptionFallback,
            DecoderFallback.ExceptionFallback);
        var renderedRtf = rendererEncoding.GetString(output.ToArray());
        var unicodeRtf = new StringBuilder(renderedRtf.Length);
        foreach (var character in renderedRtf)
        {
            if (character <= 0x7f)
            {
                unicodeRtf.Append(character);
                continue;
            }

            unicodeRtf.Append(@"\u")
                .Append(unchecked((short)character).ToString(CultureInfo.InvariantCulture))
                .Append('?');
        }
        return Encoding.ASCII.GetBytes(unicodeRtf.ToString());
    }

    private static Document CreateDocument(string client, string worker, DateOnly month, IReadOnlyList<ReportRow> sourceRows,
        bool normalizeForPdf = false)
    {
        var rows = AggregateRows(sourceRows);
        client = PresentationText(client, normalizeForPdf);
        worker = PresentationText(worker, normalizeForPdf);
        var document = new Document();
        document.Info.Title = $"Výkaz práce – {Months[month.Month - 1]} {month.Year}";
        document.Info.Author = worker;
        var normal = document.Styles[StyleNames.Normal]!;
        normal.Font.Name = "Noto Sans";
        normal.Font.Size = 9;
        normal.ParagraphFormat.SpaceAfter = Unit.FromPoint(4);
        var section = document.AddSection();
        section.PageSetup.PageFormat = PageFormat.A4;
        section.PageSetup.LeftMargin = Unit.FromCentimeter(1.7);
        section.PageSetup.RightMargin = Unit.FromCentimeter(1.7);
        section.PageSetup.TopMargin = Unit.FromCentimeter(3.2);
        section.PageSetup.BottomMargin = Unit.FromCentimeter(2);
        var header = section.Headers.Primary.AddTable();
        header.AddColumn(Unit.FromCentimeter(8.8));
        header.AddColumn(Unit.FromCentimeter(8.8));
        var headerRow = header.AddRow();
        headerRow.Cells[0].AddParagraph(client).Format.Font.Bold = true;
        headerRow.Cells[1].AddParagraph($"Dodavatel: {worker}").Format.Alignment = ParagraphAlignment.Right;
        var title = section.AddParagraph(document.Info.Title);
        title.Format.Font.Size = 17;
        title.Format.Font.Bold = true;
        title.Format.Font.Underline = Underline.Single;
        title.Format.Alignment = ParagraphAlignment.Center;
        title.Format.SpaceAfter = Unit.FromCentimeter(0.7);
        var customers = rows.GroupBy(row => row.CustomerId)
            .OrderBy(group => group.First().OfficialName ?? group.First().CustomerName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(group => group.First().Alias, StringComparer.OrdinalIgnoreCase)
            .ThenBy(group => group.Key).ToList();
        foreach (var customer in customers)
        {
            if (customers.Count > 1)
            {
                var heading = section.AddParagraph(PresentationText(
                    $"{customer.First().OfficialName ?? customer.First().CustomerName} ({customer.First().Alias})", normalizeForPdf));
                heading.Format.Font.Bold = true;
                heading.Format.SpaceBefore = Unit.FromPoint(8);
            }
            var table = section.AddTable();
            table.TopPadding = Unit.FromPoint(3);
            table.BottomPadding = Unit.FromPoint(3);
            table.AddColumn(Unit.FromCentimeter(2.6));
            table.AddColumn(Unit.FromCentimeter(13));
            table.AddColumn(Unit.FromCentimeter(2));
            DateOnly? renderedDate = null;
            foreach (var item in customer)
            {
                var first = true;
                // MigraDoc cannot split a table row across pages, so bound each description fragment.
                foreach (var fragment in DescriptionFragments(PresentationText(item.Description, normalizeForPdf)))
                {
                    var row = table.AddRow();
                    if (first)
                    {
                        if (renderedDate != item.Date)
                        {
                            row.Cells[0].AddParagraph(item.Date.ToString("d. M. yyyy", Czech));
                            renderedDate = item.Date;
                        }
                        row.Cells[2].AddParagraph(item.Hours.ToString("0.##", Czech)).Format.Alignment = ParagraphAlignment.Right;
                    }
                    row.Cells[1].AddParagraph(fragment);
                    first = false;
                }
            }
            if (customers.Count > 1)
                AddTotal(section, "Celkem", customer.Sum(row => row.Hours));
        }
        if (rows.Count == 0) section.AddParagraph("V tomto měsíci nejsou žádné záznamy.");
        AddTotal(section, customers.Count > 1 ? "Celkem za všechny zákazníky" : "Celkem",
            rows.Sum(row => row.Hours));
        var approved = section.AddParagraph();
        approved.Format.SpaceBefore = Unit.FromCentimeter(1);
        approved.Format.Font.Bold = true;
        approved.AddText("Schválil:");
        var date = section.AddParagraph();
        date.Format.SpaceBefore = Unit.FromCentimeter(0.5);
        date.Format.Font.Bold = true;
        date.AddText("Dne:");
        return document;
    }

    private static void AddTotal(Section section, string label, decimal hours)
    {
        var table = section.AddTable();
        table.Format.Font.Bold = true;
        table.TopPadding = Unit.FromPoint(5);
        table.Borders.Top.Width = 0.5;
        table.AddColumn(Unit.FromCentimeter(15.6));
        table.AddColumn(Unit.FromCentimeter(2));
        var row = table.AddRow();
        row.Cells[0].AddParagraph(label);
        row.Cells[1].AddParagraph(hours.ToString("0.##", Czech)).Format.Alignment = ParagraphAlignment.Right;
    }

    internal static IEnumerable<string> DescriptionFragments(string description)
    {
        var lines = new List<string>();
        foreach (var original in description.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            var line = original;
            while (line.Length > 120)
            {
                var split = line.LastIndexOf(' ', 119, 120);
                if (split <= 0) split = 120;
                lines.Add(line[..split]);
                line = line[split..].TrimStart(' ');
            }
            lines.Add(line);
        }
        return lines.Chunk(5).Select(chunk => string.Join("\n", chunk));
    }

    internal static void EmbedCompleteFonts()
    {
        // PDFsharp 6.2.4 can omit nested composite glyphs when subsetting fonts.
        var options = new XPdfFontOptions(PdfFontEmbedding.EmbedCompleteFontFile);
        _ = new XFont("Noto Sans", 9, XFontStyleEx.Regular, options);
        _ = new XFont("Noto Sans", 9, XFontStyleEx.Bold, options);
    }

    internal static string PresentationText(string text, bool normalizeForPdf) =>
        normalizeForPdf ? text.Normalize(NormalizationForm.FormC) : text;
}

public sealed class NotoFontResolver : IFontResolver
{
    public FontResolverInfo ResolveTypeface(string familyName, bool bold, bool italic) =>
        new(bold ? "NotoSans-Bold" : "NotoSans-Regular");

    public byte[] GetFont(string faceName) =>
        File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fonts", $"{faceName}.ttf"));
}
