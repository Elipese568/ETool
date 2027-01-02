#nullable enable

using System.Text;

namespace EliTool.Core.Text;

public enum OcrTableStatus
{
    Success,
    Empty,
    MissingBounds,
    NotATable,
    TooLarge
}

public sealed class OcrTableOptions
{
    public int MinColumns { get; set; } = 2;
    public int MaxLines { get; set; } = 2000;
    public int MaxRows { get; set; } = 1000;
    public int MaxColumns { get; set; } = 64;
    /// <summary>Vertical center tolerance as a fraction of the median line height.</summary>
    public double RowToleranceRatio { get; set; } = 0.65;
    /// <summary>A horizontal gap smaller than this is merged into one column region.</summary>
    public double ColumnGapRatio { get; set; } = 0.55;
    public double MinColumnGap { get; set; } = 8;
}

public sealed class OcrTableResult
{
    public OcrTableStatus Status { get; init; }
    public string Message { get; init; } = string.Empty;
    public IReadOnlyList<IReadOnlyList<string>> Rows { get; init; } = Array.Empty<IReadOnlyList<string>>();
    public int RowCount => Rows.Count;
    public int ColumnCount => Rows.Count == 0 ? 0 : Rows[0].Count;
    public bool IsSuccess => Status == OcrTableStatus.Success;
}

/// <summary>
/// Best-effort reconstruction of simple, axis-aligned tables from OCR line bounds.
/// It clusters lines into rows by vertical position, then uses x-projection gaps to
/// discover column regions. It does not understand merged cells, multi-line cells,
/// multi-column page layout, rotated text or tables without bounding boxes.
/// </summary>
public static class OcrTableReconstructor
{
    public static OcrTableResult Reconstruct(IEnumerable<OcrLineSource?>? sourceLines, OcrTableOptions? options = null)
    {
        var opt = options ?? new OcrTableOptions();
        if (opt.MinColumns < 2 || opt.MaxLines < 1 || opt.MaxRows < 1 || opt.MaxColumns < 2) return Fail(OcrTableStatus.TooLarge, "表格识别的参数无效。");
        if (opt.RowToleranceRatio <= 0 || opt.ColumnGapRatio <= 0 || opt.MinColumnGap < 0) return Fail(OcrTableStatus.TooLarge, "表格识别的参数无效。");

        var lines = new List<OcrLineSource>();
        if (sourceLines is not null)
        {
            foreach (var line in sourceLines)
            {
                if (line is null) continue;
                if (string.IsNullOrWhiteSpace(line.Text)) continue;
                if (!line.HasBounds) return Fail(OcrTableStatus.MissingBounds, "部分文字行缺少坐标，无法重建表格。");
                if (lines.Count >= opt.MaxLines) return Fail(OcrTableStatus.TooLarge, $"文字行超过 {opt.MaxLines} 行上限，无法重建表格。");
                lines.Add(line);
            }
        }
        if (lines.Count == 0) return Fail(OcrTableStatus.Empty, "没有可识别的文字行。");

        var heights = lines.Select(l => l.Height).OrderBy(h => h).ToArray();
        var medianHeight = heights[heights.Length / 2];
        if (medianHeight <= 0) medianHeight = 1;
        var rowTolerance = Math.Max(2.0, medianHeight * opt.RowToleranceRatio);

        var rows = new List<RowBucket>();
        foreach (var line in lines.OrderBy(l => l.Top).ThenBy(l => l.Left))
        {
            RowBucket? best = null;
            var bestDistance = double.MaxValue;
            foreach (var row in rows)
            {
                var overlap = Math.Min(line.Bottom, row.Bottom) - Math.Max(line.Top, row.Top);
                var minHeight = Math.Min(line.Height, row.Height);
                var centerDistance = Math.Abs((line.Top + line.Bottom) / 2 - (row.Top + row.Bottom) / 2);
                if (overlap >= minHeight * 0.5 || centerDistance <= rowTolerance)
                {
                    if (centerDistance < bestDistance) { best = row; bestDistance = centerDistance; }
                }
            }
            if (best is null) { rows.Add(new RowBucket(line)); }
            else best.Add(line);
        }

        // Merge horizontally overlapping line intervals, then split at sufficiently large gaps.
        var merged = new List<(double Start, double End)>();
        foreach (var line in lines.OrderBy(l => l.Left).ThenBy(l => l.Width))
        {
            var start = line.Left; var end = line.Left + line.Width;
            if (merged.Count == 0 || start > merged[^1].End) merged.Add((start, end));
            else merged[^1] = (merged[^1].Start, Math.Max(merged[^1].End, end));
        }
        var gapThreshold = Math.Max(opt.MinColumnGap, medianHeight * opt.ColumnGapRatio);
        var regions = new List<(double Start, double End)>();
        foreach (var interval in merged)
        {
            if (regions.Count == 0 || interval.Start - regions[^1].End >= gapThreshold) regions.Add(interval);
            else regions[^1] = (regions[^1].Start, Math.Max(regions[^1].End, interval.End));
        }
        if (regions.Count < opt.MinColumns)
            return Fail(OcrTableStatus.NotATable, "未检测到至少两列对齐的简单表格；可切回“纯文本”查看。");
        if (regions.Count > opt.MaxColumns)
            return Fail(OcrTableStatus.TooLarge, $"检测到的列数超过 {opt.MaxColumns} 列上限。");
        if (rows.Count > opt.MaxRows)
            return Fail(OcrTableStatus.TooLarge, $"检测到的行数超过 {opt.MaxRows} 行上限。");

        var resultRows = new List<IReadOnlyList<string>>();
        foreach (var row in rows.OrderBy(r => r.Top).ThenBy(r => r.Left))
        {
            var cells = new string[regions.Count];
            Array.Fill(cells, string.Empty);
            foreach (var line in row.Lines.OrderBy(l => l.Left))
            {
                var start = line.Left; var end = line.Left + line.Width;
                var index = 0; var bestOverlap = double.NegativeInfinity;
                for (var i = 0; i < regions.Count; i++)
                {
                    var overlap = Math.Min(end, regions[i].End) - Math.Max(start, regions[i].Start);
                    if (overlap > bestOverlap) { bestOverlap = overlap; index = i; }
                }
                var text = OcrTextFormatter.NormalizeLine(line.Text);
                if (text.Length == 0) continue;
                cells[index] = cells[index].Length == 0 ? text : cells[index] + " " + text;
            }
            resultRows.Add(cells);
        }

        if (resultRows.Count == 0) return Fail(OcrTableStatus.Empty, "没有可组成表格的文字。");
        return new OcrTableResult { Status = OcrTableStatus.Success, Rows = resultRows, Message = $"已重建 {resultRows.Count} 行 × {regions.Count} 列的简单表格。" };
    }

    private static OcrTableResult Fail(OcrTableStatus status, string message) => new() { Status = status, Message = message };

    private sealed class RowBucket
    {
        public RowBucket(OcrLineSource first) { Lines = new List<OcrLineSource> { first }; Top = first.Top; Bottom = first.Bottom; Left = first.Left; }
        public List<OcrLineSource> Lines { get; }
        public double Top { get; private set; }
        public double Bottom { get; private set; }
        public double Left { get; private set; }
        public double Height => Math.Max(1, Bottom - Top);
        public void Add(OcrLineSource line)
        {
            Lines.Add(line);
            Top = Math.Min(Top, line.Top); Bottom = Math.Max(Bottom, line.Bottom); Left = Math.Min(Left, line.Left);
        }
    }
}

/// <summary>Markdown and CSV export for reconstructed OCR tables. CSV bytes include a UTF-8 BOM.</summary>
public static class OcrTableExporter
{
    public static string ToMarkdown(OcrTableResult? table)
    {
        if (table is null || !table.IsSuccess || table.Rows.Count == 0 || table.ColumnCount == 0) return string.Empty;
        var builder = new StringBuilder();
        var columns = table.ColumnCount;
        for (var r = 0; r < table.Rows.Count; r++)
        {
            var row = table.Rows[r];
            builder.Append('|');
            for (var c = 0; c < columns; c++) builder.Append(' ').Append(EscapeMarkdown(c > row.Count ? string.Empty : row[c])).Append(" |");
            builder.Append('\n');
            if (r == 0)
            {
                builder.Append('|');
                for (var c = 0; c < columns; c++) builder.Append(" --- |");
                builder.Append('\n');
            }
        }
        return builder.ToString().TrimEnd('\n');
    }

    public static string EscapeMarkdown(string? value)
    {
        var text = (value ?? string.Empty).Trim();
        return text.Replace("\\", "\\\\").Replace("|", "\\|").Replace("\r\n", "<br>").Replace("\n", "<br>").Replace("\r", "<br>");
    }

    public static string ToCsv(OcrTableResult? table)
    {
        if (table is null || !table.IsSuccess || table.Rows.Count == 0 || table.ColumnCount == 0) return string.Empty;
        var lines = new List<string>(table.Rows.Count);
        foreach (var row in table.Rows)
        {
            var fields = new string[table.ColumnCount];
            for (var c = 0; c < fields.Length; c++) fields[c] = EscapeCsvField(c < row.Count ? row[c] : string.Empty);
            lines.Add(string.Join(",", fields));
        }
        return string.Join("\r\n", lines);
    }

    public static string EscapeCsvField(string? value)
    {
        var text = (value ?? string.Empty).Trim();
        var trimmed = text.TrimStart();
        if (trimmed.Length > 0 && (trimmed[0] == '=' || trimmed[0] == '+' || trimmed[0] == '-' || trimmed[0] == '@')) text = "'" + text;
        return "\"" + text.Replace("\"", "\"\"") + "\"";
    }

    public static byte[] ToCsvBytes(OcrTableResult? table)
    {
        var text = ToCsv(table);
        if (text.Length == 0) return Array.Empty<byte>();
        var body = Encoding.UTF8.GetBytes(text);
        var bom = Encoding.UTF8.GetPreamble();
        var result = new byte[bom.Length + body.Length];
        Buffer.BlockCopy(bom, 0, result, 0, bom.Length);
        Buffer.BlockCopy(body, 0, result, bom.Length, body.Length);
        return result;
    }
}
