using System.Globalization;
using System.Text;
using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;
using MigraDoc.Rendering;
using MigraDoc.RtfRendering;

namespace VykazPrace.Api;

public static class TaskReportPdf
{
    private static readonly CultureInfo Czech = CultureInfo.GetCultureInfo("cs-CZ");

    public static byte[] Create(string client, string worker, DateOnly from, DateOnly to,
        IReadOnlyList<TaskReportRow> sourceRows, bool projectOnly = false)
    {
        MonthlyPdf.EmbedCompleteFonts();
        var renderer = new PdfDocumentRenderer
        {
            Document = CreateDocument(client, worker, from, to, sourceRows, projectOnly, true)
        };
        renderer.RenderDocument();
        using var output = new MemoryStream();
        renderer.PdfDocument.Save(output, false);
        return output.ToArray();
    }

    public static byte[] CreateRtf(string client, string worker, DateOnly from, DateOnly to,
        IReadOnlyList<TaskReportRow> sourceRows, bool projectOnly = false)
    {
        using var output = new MemoryStream();
        new RtfDocumentRenderer().Render(
            CreateDocument(client, worker, from, to, sourceRows, projectOnly), output, false, null!);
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
            unicodeRtf.Append(@"\u").Append(unchecked((short)character)
                .ToString(CultureInfo.InvariantCulture)).Append('?');
        }
        return Encoding.ASCII.GetBytes(unicodeRtf.ToString());
    }

    public static IReadOnlyList<TaskReportRow> AggregateRows(IReadOnlyList<TaskReportRow> rows) =>
        rows.GroupBy(row => new
            {
                row.Date,
                row.Alias,
                row.WorkOrderId,
                row.WorkOrderNumber,
                row.Task,
                row.Description,
                row.EstimatedPrice
            })
            .Select(group =>
            {
                var first = group.First();
                return first with
                {
                    StartTime = null,
                    EndTime = null,
                    Hours = group.Sum(row => row.Hours)
                };
            })
            .OrderBy(row => row.Date)
            .ThenBy(row => row.Alias, StringComparer.OrdinalIgnoreCase)
            .ThenBy(row => row.WorkOrderNumber ?? "", StringComparer.OrdinalIgnoreCase)
            .ThenBy(row => row.Task, StringComparer.Ordinal)
            .ThenBy(row => row.Description, StringComparer.Ordinal)
            .ToList();

    private static Document CreateDocument(string client, string worker, DateOnly from, DateOnly to,
        IReadOnlyList<TaskReportRow> sourceRows, bool projectOnly, bool normalizeForPdf = false)
    {
        var rows = AggregateRows(sourceRows);
        client = MonthlyPdf.PresentationText(client, normalizeForPdf);
        worker = MonthlyPdf.PresentationText(worker, normalizeForPdf);
        var document = new Document();
        document.Info.Title = $"Výkaz práce podle objednávek a úkolů – {FormatDate(from)} až {FormatDate(to)}";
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

        var title = section.AddParagraph("Výkaz práce podle objednávek a úkolů");
        title.Format.Font.Size = 17;
        title.Format.Font.Bold = true;
        title.Format.SpaceAfter = Unit.FromPoint(4);
        var period = section.AddParagraph($"Období: {FormatDate(from)} – {FormatDate(to)}");
        period.Format.SpaceAfter = Unit.FromCentimeter(0.5);

        var dailyTitle = section.AddParagraph("Rozpis podle dnů");
        dailyTitle.Style = StyleNames.Heading2;
        AddDailyTable(section, rows, projectOnly, normalizeForPdf);

        var taskTitle = section.AddParagraph("Rozpis podle úkolů");
        taskTitle.Style = StyleNames.Heading2;
        taskTitle.Format.PageBreakBefore = true;
        AddTaskTables(section, rows, projectOnly, normalizeForPdf);

        var dailyTotal = rows.Sum(row => row.Hours);
        var taskTotal = rows.GroupBy(TaskKey).Sum(group => group.Sum(row => row.Hours));
        var summary = section.AddParagraph();
        summary.Format.SpaceBefore = Unit.FromPoint(10);
        summary.Format.Alignment = ParagraphAlignment.Right;
        summary.Format.Font.Bold = true;
        summary.AddLineBreak();
        summary.AddText($"Celkem podle dnů: {FormatHours(dailyTotal)}");
        summary.AddLineBreak();
        summary.AddText($"Celkem podle úkolů: {FormatHours(taskTotal)}");
        return document;
    }

    private static void AddDailyTable(Section section, IReadOnlyList<TaskReportRow> rows, bool projectOnly,
        bool normalizeForPdf)
    {
        var table = CreateTable(section, 2.5, 6.3, 6.8, 2);
        AddHeadingRow(table, "Datum", "Objednávka / úkol", "Popis práce", "Hodiny");
        foreach (var item in rows)
        {
            var first = true;
            foreach (var fragment in MonthlyPdf.DescriptionFragments(MonthlyPdf.PresentationText(item.Description, normalizeForPdf)))
            {
                var row = table.AddRow();
                if (first)
                {
                    row.Cells[0].AddParagraph(FormatDate(item.Date));
                    row.Cells[1].AddParagraph(MonthlyPdf.PresentationText(TaskLabel(item, projectOnly), normalizeForPdf));
                }
                row.Cells[2].AddParagraph(fragment);
                if (first)
                    row.Cells[3].AddParagraph(item.Hours.ToString("0.##", Czech)).Format.Alignment =
                        ParagraphAlignment.Right;
                first = false;
            }
        }
        if (rows.Count == 0) section.AddParagraph("V tomto období nejsou žádné záznamy.");
        var total = section.AddParagraph($"Celkem podle dnů: {FormatHours(rows.Sum(row => row.Hours))}");
        total.Format.Alignment = ParagraphAlignment.Right;
        total.Format.Font.Bold = true;
    }

    private static void AddTaskTables(Section section, IReadOnlyList<TaskReportRow> rows, bool projectOnly,
        bool normalizeForPdf)
    {
        var groups = rows.GroupBy(TaskKey)
            .OrderBy(group => group.First().WorkOrderNumber ?? group.First().Alias,
                StringComparer.OrdinalIgnoreCase)
            .ThenBy(group => group.First().Task, StringComparer.OrdinalIgnoreCase)
            .ToList();
        foreach (var group in groups)
        {
            var example = group.First();
            var heading = section.AddParagraph(MonthlyPdf.PresentationText(TaskLabel(example, projectOnly), normalizeForPdf));
            heading.Format.Font.Bold = true;
            heading.Format.SpaceBefore = Unit.FromPoint(8);
            heading.Format.KeepWithNext = true;
            if (example.EstimatedPrice.HasValue)
            {
                var estimate = section.AddParagraph(
                    $"Odhadovaná cena objednávky: {example.EstimatedPrice.Value.ToString("N2", Czech)} Kč");
                estimate.Format.Font.Color = Colors.DarkGray;
                estimate.Format.KeepWithNext = true;
            }

            var table = CreateTable(section, 2.5, 12.2, 2);
            AddHeadingRow(table, "Datum", "Rozpis práce", "Hodiny");
            foreach (var item in group.OrderBy(row => row.Date))
            {
                var first = true;
                foreach (var fragment in MonthlyPdf.DescriptionFragments(MonthlyPdf.PresentationText(item.Description, normalizeForPdf)))
                {
                    var row = table.AddRow();
                    if (first)
                    {
                        row.Cells[0].AddParagraph(FormatDate(item.Date));
                        row.Cells[2].AddParagraph(item.Hours.ToString("0.##", Czech)).Format.Alignment =
                            ParagraphAlignment.Right;
                    }
                    row.Cells[1].AddParagraph(fragment);
                    first = false;
                }
            }
            var subtotal = section.AddParagraph($"Úkol celkem: {FormatHours(group.Sum(row => row.Hours))}");
            subtotal.Format.Alignment = ParagraphAlignment.Right;
            subtotal.Format.Font.Bold = true;
        }
        if (groups.Count == 0) section.AddParagraph("V tomto období nejsou žádné úkoly.");
    }

    private static Table CreateTable(Section section, params double[] widths)
    {
        var table = section.AddTable();
        table.Borders.Bottom.Width = 0.3;
        table.Borders.Color = Colors.LightGray;
        table.TopPadding = Unit.FromPoint(5);
        table.BottomPadding = Unit.FromPoint(5);
        foreach (var width in widths) table.AddColumn(Unit.FromCentimeter(width));
        return table;
    }

    private static void AddHeadingRow(Table table, params string[] labels)
    {
        var row = table.AddRow();
        row.HeadingFormat = true;
        row.Format.Font.Bold = true;
        row.Shading.Color = Colors.WhiteSmoke;
        for (var index = 0; index < labels.Length; index++)
        {
            var paragraph = row.Cells[index].AddParagraph(labels[index]);
            if (labels[index] == "Hodiny") paragraph.Format.Alignment = ParagraphAlignment.Right;
        }
    }

    private static string TaskKey(TaskReportRow row) =>
        row.WorkOrderId?.ToString("N") ?? $"{row.Alias}\0{row.Task}";

    private static string TaskLabel(TaskReportRow row, bool projectOnly) =>
        string.Join(" · ", new[] { projectOnly ? null : row.Alias, row.WorkOrderNumber, row.Task }
            .Where(value => !string.IsNullOrWhiteSpace(value)));

    private static string FormatDate(DateOnly date) => date.ToString("d. M. yyyy", Czech);

    private static string FormatHours(decimal hours) => $"{hours.ToString("0.##", Czech)} h";
}
