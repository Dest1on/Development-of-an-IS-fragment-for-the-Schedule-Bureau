using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;
using ScheduleBureau.Contracts;

namespace ScheduleBureau.Documents;

internal static class DocumentExport
{
    private const string SheetNamespace = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    public static void Save(string path, DocumentResult result)
    {
        var target = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(target)!;
        var temporary = Path.Combine(directory, ".schedule-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write))
            {
                if (Path.GetExtension(target).Equals(".csv", StringComparison.OrdinalIgnoreCase)) { WriteCsv(stream, result); }
                else { WriteWorkbook(stream, result); }
            }
            File.Move(temporary, target, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary)) { File.Delete(temporary); }
        }
    }

    private static void WriteCsv(Stream stream, DocumentResult result)
    {
        using var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true), leaveOpen: true);
        writer.WriteLine(string.Join(';', result.Columns.Select(CsvCell)));
        foreach (var row in result.Rows) { writer.WriteLine(string.Join(';', row.Select(CsvCell))); }
    }

    private static string CsvCell(string value)
    {
        var start = value.AsSpan().TrimStart();
        if (!start.IsEmpty && "=+-@".Contains(start[0])) { value = "'" + value; }
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }

    private static void WriteWorkbook(Stream stream, DocumentResult result)
    {
        using var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true);
        WritePart(archive, "[Content_Types].xml", """
            <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
              <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
              <Default Extension="xml" ContentType="application/xml"/>
              <Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>
              <Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>
              <Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/>
            </Types>
            """);
        WritePart(archive, "_rels/.rels", """
            <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
              <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/>
            </Relationships>
            """);
        WritePart(archive, "xl/workbook.xml", """
            <workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"
                      xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
              <sheets><sheet name="Расписание" sheetId="1" r:id="rId1"/></sheets>
            </workbook>
            """);
        WritePart(archive, "xl/_rels/workbook.xml.rels", """
            <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
              <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/>
              <Relationship Id="rId2" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/>
            </Relationships>
            """);
        WritePart(archive, "xl/styles.xml", """
            <styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
              <fonts count="2">
                <font><sz val="11"/><name val="Calibri"/></font>
                <font><b/><color rgb="FFFFFFFF"/><sz val="11"/><name val="Calibri"/></font>
              </fonts>
              <fills count="3">
                <fill><patternFill patternType="none"/></fill>
                <fill><patternFill patternType="gray125"/></fill>
                <fill><patternFill patternType="solid"><fgColor rgb="FF1D51C2"/><bgColor indexed="64"/></patternFill></fill>
              </fills>
              <borders count="1"><border><left/><right/><top/><bottom/><diagonal/></border></borders>
              <cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs>
              <cellXfs count="2">
                <xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0"/>
                <xf numFmtId="0" fontId="1" fillId="2" borderId="0" xfId="0" applyFont="1" applyFill="1"/>
              </cellXfs>
              <cellStyles count="1"><cellStyle name="Normal" xfId="0" builtinId="0"/></cellStyles>
            </styleSheet>
            """);
        using var sheet = archive.CreateEntry("xl/worksheets/sheet1.xml").Open();
        using var xml = XmlWriter.Create(sheet, new XmlWriterSettings { Encoding = new UTF8Encoding(false) });
        xml.WriteStartElement("worksheet", SheetNamespace);
        xml.WriteStartElement("sheetViews", SheetNamespace);
        xml.WriteStartElement("sheetView", SheetNamespace);
        xml.WriteAttributeString("workbookViewId", "0");
        xml.WriteStartElement("pane", SheetNamespace);
        xml.WriteAttributeString("ySplit", "1");
        xml.WriteAttributeString("topLeftCell", "A2");
        xml.WriteAttributeString("activePane", "bottomLeft");
        xml.WriteAttributeString("state", "frozen");
        xml.WriteEndElement();
        xml.WriteEndElement();
        xml.WriteEndElement();

        xml.WriteStartElement("cols", SheetNamespace);
        for (var index = 0; index < result.Columns.Count; index++)
        {
            var width = result.Columns[index].Length;
            foreach (var row in result.Rows) { width = Math.Max(width, row[index].Length); }
            var number = (index + 1).ToString(CultureInfo.InvariantCulture);
            xml.WriteStartElement("col", SheetNamespace);
            xml.WriteAttributeString("min", number);
            xml.WriteAttributeString("max", number);
            xml.WriteAttributeString("width", Math.Clamp(width + 3, 12, 58).ToString(CultureInfo.InvariantCulture));
            xml.WriteAttributeString("customWidth", "1");
            xml.WriteEndElement();
        }
        xml.WriteEndElement();

        xml.WriteStartElement("sheetData", SheetNamespace);
        WriteRow(xml, result.Columns, 1);
        for (var row = 0; row < result.Rows.Count; row++) { WriteRow(xml, result.Rows[row], row + 2); }
        xml.WriteEndElement();
        if (result.Columns.Count > 0 && result.Rows.Count > 0)
        {
            xml.WriteStartElement("autoFilter", SheetNamespace);
            xml.WriteAttributeString("ref", $"A1:{ColumnName(result.Columns.Count)}{result.Rows.Count + 1}");
            xml.WriteEndElement();
        }
        xml.WriteEndElement();
    }

    private static void WriteRow(XmlWriter xml, IReadOnlyList<string> values, int row)
    {
        xml.WriteStartElement("row", SheetNamespace);
        xml.WriteAttributeString("r", row.ToString(CultureInfo.InvariantCulture));
        for (var col = 0; col < values.Count; col++)
        {
            xml.WriteStartElement("c", SheetNamespace);
            xml.WriteAttributeString("r", $"{ColumnName(col + 1)}{row}");
            xml.WriteAttributeString("t", "inlineStr");
            if (row == 1) { xml.WriteAttributeString("s", "1"); }
            xml.WriteStartElement("is", SheetNamespace);
            xml.WriteStartElement("t", SheetNamespace);
            xml.WriteAttributeString("xml", "space", null, "preserve");
            xml.WriteString(XmlText(values[col]));
            xml.WriteEndElement();
            xml.WriteEndElement();
            xml.WriteEndElement();
        }
        xml.WriteEndElement();
    }

    private static string XmlText(string text)
    {
        var clean = new StringBuilder(text.Length);
        foreach (var rune in text.EnumerateRunes())
        {
            if (rune.Value is 9 or 10 or 13 or (>= 32 and <= 0xD7FF) or (>= 0xE000 and <= 0xFFFD) or >= 0x10000)
            {
                if (clean.Length + rune.Utf16SequenceLength > 32767) { break; }
                clean.Append(rune.ToString());
            }
        }
        return clean.ToString();
    }

    private static string ColumnName(int column)
    {
        var name = "";
        for (; column > 0; column = (column - 1) / 26) { name = (char)('A' + (column - 1) % 26) + name; }
        return name;
    }

    private static void WritePart(ZipArchive archive, string path, string xml)
    {
        using var writer = new StreamWriter(archive.CreateEntry(path).Open(), new UTF8Encoding(false));
        writer.Write(xml);
    }
}
