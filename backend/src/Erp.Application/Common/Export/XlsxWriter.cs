using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace Erp.Application.Common.Export;

public enum XlsxCellKind
{
    Text,
    Integer,
    Money,
    DateTime
}

/// <summary>One cell. A number is written as a number, so a column can be summed instead of read as text.</summary>
public readonly record struct XlsxCell
{
    private XlsxCell(string? text, decimal? number, DateTime? date, XlsxCellKind kind, bool bold)
    {
        Text = text;
        Number = number;
        Date = date;
        Kind = kind;
        Bold = bold;
    }

    public string? Text { get; }
    public decimal? Number { get; }
    public DateTime? Date { get; }
    public XlsxCellKind Kind { get; }
    public bool Bold { get; }

    public static XlsxCell T(string? text, bool bold = false) =>
        new(text, null, null, XlsxCellKind.Text, bold);

    public static XlsxCell N(int value) => new(null, value, null, XlsxCellKind.Integer, false);

    public static XlsxCell M(decimal value) => new(null, value, null, XlsxCellKind.Money, false);

    public static XlsxCell D(DateTime value) => new(null, null, value, XlsxCellKind.DateTime, false);
}

public enum XlsxRowStyle
{
    Normal,
    Title,
    Header,
    Total,
    Section,

    /// <summary>A single sentence across the whole width, for "no rows in this period" and the like.</summary>
    Note
}

public sealed class XlsxRow
{
    public XlsxRow(XlsxRowStyle style, params XlsxCell[] cells)
    {
        Style = style;
        Cells = cells;
    }

    public XlsxRowStyle Style { get; }
    public IReadOnlyList<XlsxCell> Cells { get; }
}

public sealed class XlsxSheet
{
    public XlsxSheet(string name, params double[] columnWidths)
    {
        Name = name;
        ColumnWidths = columnWidths;
    }

    public string Name { get; }
    public IReadOnlyList<double> ColumnWidths { get; }
    public List<XlsxRow> Rows { get; } = new();

    public XlsxSheet Add(XlsxRowStyle style, params XlsxCell[] cells)
    {
        Rows.Add(new XlsxRow(style, cells));
        return this;
    }

    public XlsxSheet Title(string text) => Add(XlsxRowStyle.Title, XlsxCell.T(text));

    public XlsxSheet Section(string text) => Add(XlsxRowStyle.Section, XlsxCell.T(text));

    public XlsxSheet Blank() => Add(XlsxRowStyle.Normal);

    public XlsxSheet Label(string label, XlsxCell value) =>
        Add(XlsxRowStyle.Normal, XlsxCell.T(label, bold: true), value);

    public XlsxSheet Header(params string[] headers) =>
        Add(XlsxRowStyle.Header, headers.Select(header => XlsxCell.T(header)).ToArray());

    public XlsxSheet Note(string text) => Add(XlsxRowStyle.Note, XlsxCell.T(text));
}

/// <summary>
/// Writes a real .xlsx: a zip of SpreadsheetML parts, built here rather than through a package, because the
/// whole workbook has to be produced with nothing but the framework - no new dependency, no service, no
/// licence to check.
///
/// Every sheet is right-to-left, so the first column sits on the right where an Arabic reader starts, and
/// carries the same three decisions: a bold header row on a dark fill, a bordered table body, and money as
/// a number with two decimals.
/// </summary>
public static class XlsxWriter
{
    private const string SheetContentType =
        "application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml";

    public static byte[] Write(IReadOnlyList<XlsxSheet> sheets)
    {
        if (sheets.Count == 0) throw new ArgumentException("A workbook needs at least one sheet.", nameof(sheets));

        using var buffer = new MemoryStream();

        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            AddText(zip, "[Content_Types].xml", ContentTypes(sheets.Count));
            AddText(zip, "_rels/.rels", RootRelationships());
            AddText(zip, "xl/workbook.xml", Workbook(sheets));
            AddText(zip, "xl/_rels/workbook.xml.rels", WorkbookRelationships(sheets.Count));
            AddText(zip, "xl/styles.xml", Styles());

            for (var index = 0; index < sheets.Count; index++)
                AddText(zip, $"xl/worksheets/sheet{index + 1}.xml", Sheet(sheets[index]));
        }

        return buffer.ToArray();
    }

    private static void AddText(ZipArchive zip, string path, string content)
    {
        var entry = zip.CreateEntry(path, CompressionLevel.Optimal);
        using var stream = entry.Open();
        using var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        writer.Write(content);
    }

    private static string ContentTypes(int sheetCount)
    {
        var builder = new StringBuilder();
        builder.Append("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?>""");
        builder.Append("""<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">""");
        builder.Append("""<Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>""");
        builder.Append("""<Default Extension="xml" ContentType="application/xml"/>""");
        builder.Append("""<Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>""");
        builder.Append("""<Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/>""");

        for (var index = 1; index <= sheetCount; index++)
            builder.Append($"""<Override PartName="/xl/worksheets/sheet{index}.xml" ContentType="{SheetContentType}"/>""");

        builder.Append("</Types>");
        return builder.ToString();
    }

    private static string RootRelationships() =>
        """<?xml version="1.0" encoding="UTF-8" standalone="yes"?>"""
        + """<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">"""
        + """<Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/>"""
        + "</Relationships>";

    private static string Workbook(IReadOnlyList<XlsxSheet> sheets)
    {
        var builder = new StringBuilder();
        builder.Append("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?>""");
        builder.Append("""<workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">""");
        builder.Append("""<workbookView rightToLeft="1"/>""");
        builder.Append("<sheets>");

        for (var index = 0; index < sheets.Count; index++)
            builder.Append($"""<sheet name="{Escape(SafeSheetName(sheets[index].Name, index))}" sheetId="{index + 1}" r:id="rId{index + 1}"/>""");

        builder.Append("</sheets></workbook>");
        return builder.ToString();
    }

    private static string WorkbookRelationships(int sheetCount)
    {
        var builder = new StringBuilder();
        builder.Append("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?>""");
        builder.Append("""<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">""");

        for (var index = 1; index <= sheetCount; index++)
            builder.Append($"""<Relationship Id="rId{index}" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet{index}.xml"/>""");

        builder.Append($"""<Relationship Id="rId{sheetCount + 1}" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/>""");
        builder.Append("</Relationships>");
        return builder.ToString();
    }

    /// <summary>
    /// Cell formats, in the order the sheet writer refers to them:
    /// 0 default, 1 title, 2 header, 3 bordered text, 4 money, 5 integer, 6 date/time, 7 bold label,
    /// 8 bold money total, 9 section band, 10 bold text.
    /// </summary>
    private static string Styles() =>
        """<?xml version="1.0" encoding="UTF-8" standalone="yes"?>"""
        + """<styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">"""
        + """<numFmts count="2">"""
        + """<numFmt numFmtId="164" formatCode="yyyy-mm-dd hh:mm"/>"""
        + """<numFmt numFmtId="165" formatCode="#,##0.00"/>"""
        + """</numFmts>"""
        + """<fonts count="5">"""
        + """<font><sz val="11"/><name val="Calibri"/></font>"""
        + """<font><b/><sz val="11"/><name val="Calibri"/></font>"""
        + """<font><b/><sz val="14"/><name val="Calibri"/></font>"""
        + """<font><b/><sz val="11"/><color rgb="FFFFFFFF"/><name val="Calibri"/></font>"""
        + """<font><i/><sz val="11"/><color rgb="FF5B6B66"/><name val="Calibri"/></font>"""
        + """</fonts>"""
        + """<fills count="4">"""
        + """<fill><patternFill patternType="none"/></fill>"""
        + """<fill><patternFill patternType="gray125"/></fill>"""
        + """<fill><patternFill patternType="solid"><fgColor rgb="FF1F4E4A"/><bgColor indexed="64"/></patternFill></fill>"""
        + """<fill><patternFill patternType="solid"><fgColor rgb="FFEDE7DC"/><bgColor indexed="64"/></patternFill></fill>"""
        + """</fills>"""
        + """<borders count="2">"""
        + """<border><left/><right/><top/><bottom/><diagonal/></border>"""
        + """<border><left style="thin"><color rgb="FFD8D2C6"/></left><right style="thin"><color rgb="FFD8D2C6"/></right><top style="thin"><color rgb="FFD8D2C6"/></top><bottom style="thin"><color rgb="FFD8D2C6"/></bottom><diagonal/></border>"""
        + """</borders>"""
        + """<cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs>"""
        + """<cellXfs count="12">"""
        + """<xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0"/>"""
        + """<xf numFmtId="0" fontId="2" fillId="0" borderId="0" xfId="0" applyFont="1"/>"""
        + """<xf numFmtId="0" fontId="3" fillId="2" borderId="1" xfId="0" applyFont="1" applyFill="1" applyBorder="1" applyAlignment="1"><alignment horizontal="center" vertical="center" wrapText="1"/></xf>"""
        + """<xf numFmtId="0" fontId="0" fillId="0" borderId="1" xfId="0" applyBorder="1" applyAlignment="1"><alignment vertical="top" wrapText="1"/></xf>"""
        + """<xf numFmtId="165" fontId="0" fillId="0" borderId="1" xfId="0" applyNumberFormat="1" applyBorder="1" applyAlignment="1"><alignment vertical="top"/></xf>"""
        + """<xf numFmtId="3" fontId="0" fillId="0" borderId="1" xfId="0" applyNumberFormat="1" applyBorder="1" applyAlignment="1"><alignment horizontal="center" vertical="top"/></xf>"""
        + """<xf numFmtId="164" fontId="0" fillId="0" borderId="1" xfId="0" applyNumberFormat="1" applyBorder="1" applyAlignment="1"><alignment vertical="top"/></xf>"""
        + """<xf numFmtId="0" fontId="1" fillId="0" borderId="0" xfId="0" applyFont="1"/>"""
        + """<xf numFmtId="165" fontId="1" fillId="0" borderId="1" xfId="0" applyNumberFormat="1" applyFont="1" applyBorder="1"/>"""
        + """<xf numFmtId="0" fontId="1" fillId="3" borderId="1" xfId="0" applyFont="1" applyFill="1" applyBorder="1"/>"""
        + """<xf numFmtId="0" fontId="1" fillId="0" borderId="1" xfId="0" applyFont="1" applyBorder="1" applyAlignment="1"><alignment vertical="top" wrapText="1"/></xf>"""
        + """<xf numFmtId="0" fontId="4" fillId="0" borderId="0" xfId="0" applyFont="1" applyAlignment="1"><alignment vertical="center"/></xf>"""
        + """</cellXfs>"""
        + """<cellStyles count="1"><cellStyle name="Normal" xfId="0" builtinId="0"/></cellStyles>"""
        + """</styleSheet>""";

    private static string Sheet(XlsxSheet sheet)
    {
        var builder = new StringBuilder();
        builder.Append("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?>""");
        builder.Append("""<worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">""");
        builder.Append("""<sheetViews><sheetView rightToLeft="1" workbookViewId="0"/></sheetViews>""");
        builder.Append("""<sheetFormatPr defaultRowHeight="15"/>""");

        // Fit to one page wide: these tables are read and printed, and a five-column report split across two
        // pages because the paper is portrait is not legible. Landscape, scaled to the width.
        builder.Append("""<sheetPr><pageSetUpPr fitToPage="1"/></sheetPr>""");

        if (sheet.ColumnWidths.Count > 0)
        {
            builder.Append("<cols>");
            for (var index = 0; index < sheet.ColumnWidths.Count; index++)
            {
                var width = sheet.ColumnWidths[index].ToString("0.##", CultureInfo.InvariantCulture);
                builder.Append($"""<col min="{index + 1}" max="{index + 1}" width="{width}" customWidth="1"/>""");
            }

            builder.Append("</cols>");
        }

        builder.Append("<sheetData>");

        for (var rowIndex = 0; rowIndex < sheet.Rows.Count; rowIndex++)
        {
            var row = sheet.Rows[rowIndex];
            var rowNumber = rowIndex + 1;
            // A header row is taller on purpose: an Arabic column title such as "المبلغ المحصل (ج.م)"
            // wraps to two lines, and a 16-point row would cut the second one off.
            var height = row.Style switch
            {
                XlsxRowStyle.Title => 22,
                XlsxRowStyle.Header => 30,
                XlsxRowStyle.Note => 18,
                _ => 16
            };
            builder.Append($"""<row r="{rowNumber}" ht="{height}" customHeight="1">""");

            for (var columnIndex = 0; columnIndex < row.Cells.Count; columnIndex++)
                builder.Append(Cell(ColumnName(columnIndex) + rowNumber, row.Cells[columnIndex], row.Style));

            builder.Append("</row>");
        }

        builder.Append("</sheetData>");

        var notes = sheet.Rows
            .Select((row, index) => (row, number: index + 1))
            .Where(entry => entry.row.Style == XlsxRowStyle.Note)
            .Select(entry => $"A{entry.number}:{ColumnName(Math.Max(sheet.ColumnWidths.Count, 1) - 1)}{entry.number}")
            .ToList();

        if (notes.Count > 0)
        {
            builder.Append($"""<mergeCells count="{notes.Count}">""");
            foreach (var reference in notes) builder.Append($"""<mergeCell ref="{reference}"/>""");
            builder.Append("</mergeCells>");
        }

        builder.Append("""<pageMargins left="0.4" right="0.4" top="0.5" bottom="0.5" header="0.3" footer="0.3"/>""");
        builder.Append("""<pageSetup paperSize="9" orientation="landscape" fitToWidth="1" fitToHeight="0"/>""");
        builder.Append("</worksheet>");
        return builder.ToString();
    }

    private static string Cell(string reference, XlsxCell cell, XlsxRowStyle rowStyle)
    {
        if (rowStyle == XlsxRowStyle.Title) return Inline(reference, 1, cell.Text);
        if (rowStyle == XlsxRowStyle.Header) return Inline(reference, 2, cell.Text);
        if (rowStyle == XlsxRowStyle.Section) return Inline(reference, 9, cell.Text);
        if (rowStyle == XlsxRowStyle.Note) return Inline(reference, 11, cell.Text);

        var style = cell.Kind switch
        {
            XlsxCellKind.Money => rowStyle == XlsxRowStyle.Total ? 8 : 4,
            XlsxCellKind.Integer => 5,
            XlsxCellKind.DateTime => 6,
            _ => cell.Bold ? 10 : 3
        };

        return cell.Kind switch
        {
            XlsxCellKind.Money => $"""<c r="{reference}" s="{style}"><v>{Number(cell.Number ?? 0m)}</v></c>""",
            XlsxCellKind.Integer => $"""<c r="{reference}" s="{style}"><v>{Number(cell.Number ?? 0m)}</v></c>""",
            XlsxCellKind.DateTime => $"""<c r="{reference}" s="{style}"><v>{ExcelSerial(cell.Date ?? DateTime.UnixEpoch)}</v></c>""",
            _ => Inline(reference, style, cell.Text)
        };
    }

    private static string Inline(string reference, int style, string? text) =>
        $"""<c r="{reference}" s="{style}" t="inlineStr"><is><t xml:space="preserve">{Escape(text ?? string.Empty)}</t></is></c>""";

    private static string Number(decimal value) => value.ToString("0.####", CultureInfo.InvariantCulture);

    /// <summary>
    /// Excel counts days from 1899-12-30; a date cell holds that count and the style formats it. The value is
    /// taken as it is written: a spreadsheet date has no time zone, so converting here would shift a time the
    /// caller already placed in the reader's zone.
    /// </summary>
    private static string ExcelSerial(DateTime value) =>
        (value - new DateTime(1899, 12, 30, 0, 0, 0, DateTimeKind.Unspecified)).TotalDays
        .ToString("0.#####", CultureInfo.InvariantCulture);

    private static string ColumnName(int index)
    {
        var name = string.Empty;
        var current = index;

        do
        {
            name = (char)('A' + current % 26) + name;
            current = current / 26 - 1;
        } while (current >= 0);

        return name;
    }

    /// <summary>Excel refuses : \ / ? * [ ] in a sheet name and stops at 31 characters.</summary>
    private static string SafeSheetName(string name, int index)
    {
        var cleaned = new string(name.Where(c => c is not (':' or '\\' or '/' or '?' or '*' or '[' or ']')).ToArray()).Trim();
        if (cleaned.Length == 0) cleaned = $"Sheet{index + 1}";
        return cleaned.Length > 31 ? cleaned[..31] : cleaned;
    }

    private static string Escape(string value)
    {
        var builder = new StringBuilder(value.Length + 16);

        foreach (var character in value)
        {
            switch (character)
            {
                case '&': builder.Append("&amp;"); break;
                case '<': builder.Append("&lt;"); break;
                case '>': builder.Append("&gt;"); break;
                case '"': builder.Append("&quot;"); break;
                case '\'': builder.Append("&apos;"); break;
                default:
                    // XML 1.0 forbids these outright; a stray control character from user text must not
                    // produce a workbook Excel refuses to open.
                    if (character < 0x20 && character is not ('\t' or '\n' or '\r')) break;
                    builder.Append(character);
                    break;
            }
        }

        return builder.ToString();
    }
}
