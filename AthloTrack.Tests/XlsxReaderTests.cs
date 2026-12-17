using System.IO.Compression;
using System.Text;
using AthloTrack.Core.Data;
using AthloTrack.Core.Files;

namespace AthloTrack.Tests;

/// <summary>«Αρχεία»: an Excel file as the athlete sees it in the app.</summary>
public sealed class XlsxReaderTests
{
    private const string Ns = "xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"";

    /// <summary>A small .xlsx: sheets as (name, sheet XML body, hidden), shared strings and the styles part.</summary>
    internal static byte[] Build((string Name, string Body, bool Hidden)[] sheets, string[]? strings = null, string? styles = null,
        string? workbookPr = null, Dictionary<string, string>? extra = null)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            void Put(string path, string text)
            {
                using var w = new StreamWriter(zip.CreateEntry(path).Open(), new UTF8Encoding(false));
                w.Write(text);
            }

            var list = new StringBuilder();
            var rels = new StringBuilder();
            for (var i = 0; i < sheets.Length; i++)
            {
                var (name, body, hidden) = sheets[i];
                list.Append($"<sheet name=\"{name}\" sheetId=\"{i + 1}\" r:id=\"rId{i + 1}\"{(hidden ? " state=\"hidden\"" : "")}/>");
                rels.Append($"<Relationship Id=\"rId{i + 1}\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet{i + 1}.xml\"/>");
                Put($"xl/worksheets/sheet{i + 1}.xml", $"<worksheet {Ns}>{body}</worksheet>");
            }
            Put("xl/workbook.xml", $"<workbook {Ns}>{workbookPr}<sheets>{list}</sheets></workbook>");
            Put("xl/_rels/workbook.xml.rels",
                $"<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">{rels}</Relationships>");
            if (strings is not null)
                Put("xl/sharedStrings.xml", $"<sst {Ns}>{string.Concat(strings.Select(s => $"<si><t>{s}</t></si>"))}</sst>");
            foreach (var (path, text) in extra ?? []) Put(path, text);
            if (styles is not null) Put("xl/styles.xml", $"<styleSheet {Ns}>{styles}</styleSheet>");
        }
        return ms.ToArray();
    }

    private static XlsxSheet One(string body, string[]? strings = null, string? styles = null) =>
        XlsxReader.Read(Build([("Πρόγραμμα", body, false)], strings, styles)).Sheets.Single();

    // fonts: 0 normal, 1 bold+red. fills: 0 none, 1 gray125, 2 solid yellow, 3 solid theme accent1.
    // xfs: 0 plain, 1 date (14), 2 two decimals (2), 3 bold red centred, 4 yellow fill, 5 percent (10),
    // 6 custom "#,##0.0 €", 7 time (20), 8 theme fill.
    private const string Styles = """
        <numFmts count="1"><numFmt numFmtId="164" formatCode="#,##0.0\ &quot;€&quot;"/></numFmts>
        <fonts><font><sz val="11"/></font><font><b/><sz val="14"/><color rgb="FFFF0000"/></font></fonts>
        <fills><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill>
          <fill><patternFill patternType="solid"><fgColor rgb="FFFFFF00"/></patternFill></fill>
          <fill><patternFill patternType="solid"><fgColor theme="4"/></patternFill></fill></fills>
        <cellXfs>
          <xf numFmtId="0" fontId="0" fillId="0"/>
          <xf numFmtId="14" fontId="0" fillId="0" applyNumberFormat="1"/>
          <xf numFmtId="2" fontId="0" fillId="0"/>
          <xf numFmtId="0" fontId="1" fillId="0"><alignment horizontal="center"/></xf>
          <xf numFmtId="0" fontId="0" fillId="2"/>
          <xf numFmtId="10" fontId="0" fillId="0"/>
          <xf numFmtId="164" fontId="0" fillId="0"/>
          <xf numFmtId="20" fontId="0" fillId="0"/>
          <xf numFmtId="0" fontId="0" fillId="3"/>
        </cellXfs>
        """;

    [Fact]
    public void Text_numbers_and_shared_strings_are_read_in_place()
    {
        var sheet = One("""
            <sheetData>
              <row r="1"><c r="A1" t="s"><v>0</v></c><c r="B1" t="s"><v>1</v></c></row>
              <row r="2"><c r="A2" t="s"><v>2</v></c><c r="B2"><v>12</v></c><c r="C2" t="inlineStr"><is><t>3x10</t></is></c></row>
            </sheetData>
            """, ["Άσκηση", "Επαναλήψεις", "Πιέσεις πάγκου"]);

        Assert.Equal("Πρόγραμμα", sheet.Name);
        Assert.Equal(2, sheet.Rows.Count);
        Assert.Equal(3, sheet.ColumnCount);
        Assert.Equal("Άσκηση", sheet.Rows[0][0]!.Text);
        Assert.Equal("Πιέσεις πάγκου", sheet.Rows[1][0]!.Text);
        Assert.Equal("12", sheet.Rows[1][1]!.Text);
        Assert.True(sheet.Rows[1][1]!.IsNumber);
        Assert.Equal("3x10", sheet.Rows[1][2]!.Text);
        Assert.Null(sheet.Rows[0][2]);
    }

    [Fact]
    public void Numbers_dates_and_times_look_as_in_Greek_Excel()
    {
        var sheet = One("""
            <sheetData><row r="1">
              <c r="A1" s="1"><v>46356</v></c>
              <c r="B1" s="2"><v>72.5</v></c>
              <c r="C1" s="5"><v>0.125</v></c>
              <c r="D1" s="6"><v>1234.56</v></c>
              <c r="E1" s="7"><v>0.75</v></c>
              <c r="F1"><v>0.30000000000000004</v></c>
              <c r="G1" t="b"><v>1</v></c>
              <c r="H1" t="str"><f>A1&amp;"x"</f><v>τύπος</v></c>
            </row></sheetData>
            """, styles: Styles);

        var row = sheet.Rows[0];
        Assert.Equal("30/11/2026", row[0]!.Text);
        Assert.Equal("72,50", row[1]!.Text);
        Assert.Equal("12,50%", row[2]!.Text);
        Assert.Equal("1.234,6 €", row[3]!.Text);
        Assert.Equal("18:00", row[4]!.Text);
        Assert.Equal("0,3", row[5]!.Text); // no float noise
        Assert.Equal("ΑΛΗΘΕΣ", row[6]!.Text);
        Assert.Equal("τύπος", row[7]!.Text); // a formula: Excel's last value
    }

    [Fact]
    public void Bold_colours_fills_and_alignment_are_kept()
    {
        var sheet = One("""
            <sheetData><row r="1">
              <c r="A1" s="3" t="inlineStr"><is><t>Εβδομάδα 1</t></is></c>
              <c r="B1" s="4"/>
              <c r="C1" s="8"/>
              <c r="D1" s="0"/>
            </row></sheetData>
            """, styles: Styles);

        var title = sheet.Rows[0][0]!;
        Assert.True(title.Bold);
        Assert.Equal(0xFF0000u, title.Color);
        Assert.Equal(CellAlign.Center, title.Align);
        Assert.Equal(14, title.FontSize);
        Assert.Equal(0xFFFF00u, sheet.Rows[0][1]!.Fill); // empty but coloured: still shown
        Assert.Equal(0x4472C4u, sheet.Rows[0][2]!.Fill); // theme accent1 (default theme)
        Assert.Equal(3, sheet.ColumnCount); // D1: empty, no fill
    }

    [Fact]
    public void Merged_cells_widths_and_frozen_rows()
    {
        var sheet = One("""
            <sheetViews><sheetView workbookViewId="0"><pane ySplit="1" topLeftCell="A2" state="frozen"/></sheetView></sheetViews>
            <cols><col min="1" max="1" width="30" customWidth="1"/><col min="2" max="3" width="12" customWidth="1"/></cols>
            <sheetData>
              <row r="1"><c r="A1" t="inlineStr"><is><t>Δεκέμβριος</t></is></c></row>
              <row r="2" ht="30" customHeight="1"><c r="A2" t="inlineStr"><is><t>Δευτέρα</t></is></c><c r="C2"><v>5</v></c></row>
            </sheetData>
            <mergeCells count="1"><mergeCell ref="A1:C1"/></mergeCells>
            """);

        Assert.Equal(new XlsxMerge(0, 0, 1, 3), sheet.Merges.Single());
        Assert.Equal([30d, 12d, 12d], sheet.ColumnWidths);
        Assert.Equal(30, sheet.RowHeights[1]);
        Assert.Equal(1, sheet.FrozenRows);
    }

    [Fact]
    public void Hidden_sheets_rows_and_columns_are_left_out()
    {
        var bytes = Build(
        [
            ("Ορατό", """
                <cols><col min="2" max="2" width="10" hidden="1"/></cols>
                <sheetData>
                  <row r="1"><c r="A1"><v>1</v></c><c r="B1"><v>2</v></c><c r="C1"><v>3</v></c></row>
                  <row r="2" hidden="1"><c r="A2"><v>4</v></c></row>
                  <row r="3"><c r="A3"><v>5</v></c></row>
                </sheetData>
                """, false),
            ("Κρυφό", "<sheetData><row r=\"1\"><c r=\"A1\"><v>9</v></c></row></sheetData>", true),
        ]);

        var sheet = XlsxReader.Read(bytes).Sheets.Single();
        Assert.Equal(["1", "3"], sheet.Rows[0].Select(c => c!.Text));
        Assert.Equal("5", sheet.Rows[1][0]!.Text);
        Assert.Equal(2, sheet.Rows.Count);
    }

    [Fact]
    public void Several_sheets_in_order()
    {
        var bytes = Build(
        [
            ("Εβδομάδα 1", "<sheetData/>", false),
            ("Εβδομάδα 2", "<sheetData><row r=\"3\"><c r=\"B3\"><v>7</v></c></row></sheetData>", false),
        ]);

        var sheets = XlsxReader.Read(bytes).Sheets;
        Assert.Equal(["Εβδομάδα 1", "Εβδομάδα 2"], sheets.Select(s => s.Name));
        Assert.True(sheets[0].IsEmpty);
        Assert.Equal("7", sheets[1].Rows[2][1]!.Text); // empty rows/columns before it stay
    }

    [Fact]
    public void A_huge_sheet_is_cut_with_a_notice()
    {
        var rows = string.Concat(Enumerable.Range(1, XlsxReader.MaxRows + 5).Select(r => $"<row r=\"{r}\"><c r=\"A{r}\"><v>{r}</v></c></row>"));
        var sheet = One($"<sheetData>{rows}</sheetData>");

        Assert.Equal(XlsxReader.MaxRows, sheet.Rows.Count);
        Assert.True(sheet.Truncated);
    }

    [Fact]
    public void Not_an_xlsx_is_refused_in_Greek()
    {
        var ex = Assert.Throws<XlsxException>(() => XlsxReader.Read(Encoding.UTF8.GetBytes("όχι excel")));
        Assert.Contains(".xlsx", ex.Message);

        // A zip that isn't a workbook (e.g. a .docx).
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true)) zip.CreateEntry("word/document.xml");
        Assert.Throws<XlsxException>(() => XlsxReader.Read(ms.ToArray()));

        Assert.Throws<AthleteFileException>(() => AthleteFileRepository.Check(Encoding.UTF8.GetBytes("x")));
    }

    [Fact]
    public void The_title_comes_from_the_file_name()
    {
        Assert.Equal("Πρόγραμμα Δεκεμβρίου", AthleteFileRepository.TitleFrom("Πρόγραμμα Δεκεμβρίου.xlsx"));
        Assert.Equal("Αρχείο", AthleteFileRepository.TitleFrom(".xlsx"));
    }

    // ---- formulas saved without their value (made by programs other than Excel) ----

    private static object? Calc(string formula, Dictionary<string, object>? cells = null, Dictionary<string, string>? more = null)
    {
        var values = (cells ?? []).ToDictionary(c => XlsxReader.Reference(c.Key)!.Value, c => c.Value);
        var formulas = (more ?? []).ToDictionary(c => XlsxReader.Reference(c.Key)!.Value, c => c.Value);
        formulas[(99, 0)] = formula;
        return new Formula.Sheet(values, formulas).ValueAt(99, 0);
    }

    [Fact]
    public void What_coaches_calculate()
    {
        var cells = new Dictionary<string, object> { ["A1"] = 100d, ["A2"] = 42.5d, ["A3"] = "σημείωση", ["B1"] = 0.85d };

        Assert.Equal(142.5, Calc("SUM(A1:A3)", cells)); // text in a range is left out
        Assert.Equal(71.25, Calc("AVERAGE(A1:A3)", cells));
        Assert.Equal(85d, Calc("A1*B1", cells)); // 85% of 1RM
        Assert.Equal(85d, Calc("A1*85%", cells));
        Assert.Equal(77.5, Calc("MROUND(A1*0.77,2.5)", cells)); // to the nearest 2.5 kg plate
        Assert.Equal(7d, Calc("1+2*3"));
        Assert.Equal(9d, Calc("(1+2)*3"));
        Assert.Equal(8d, Calc("2^3"));
        Assert.Equal(-5d, Calc("-A1/20", cells));
        Assert.Equal(2.68, Calc("ROUND(2.675,2)"));
        Assert.Equal(0.29, Calc("ROUNDDOWN(0.29,2)"));
        Assert.Equal(2.4, Calc("ROUNDUP(2.31,1)"));
        Assert.Equal(100d, Calc("MAX(A1:A2)", cells));
        Assert.Equal(2d, Calc("COUNT(A1:A3)", cells));
        Assert.Equal(3d, Calc("COUNTA(A1:A3)", cells));
        Assert.Equal("βαρύ", Calc("IF(A1>=90,\"βαρύ\",\"ελαφρύ\")", cells));
        Assert.Equal("100 kg", Calc("A1&\" kg\"", cells));
        Assert.Equal(true, Calc("AND(A1>50,A2<50)", cells));
        Assert.Equal(3d, Calc("_xlfn.CEILING.MATH(2.2)"));
    }

    [Fact]
    public void A_formula_using_another_formula()
    {
        var cells = new Dictionary<string, object> { ["A1"] = 4d };
        Assert.Equal(16d, Calc("B1*2", cells, new() { ["B1"] = "A1*2" }));
    }

    [Fact]
    public void What_cant_be_calculated_stays_empty()
    {
        var cells = new Dictionary<string, object> { ["A1"] = "κείμενο" };
        Assert.Null(Calc("Φύλλο2!A1*2"));      // another sheet
        Assert.Null(Calc("VLOOKUP(1,A1:B2,2)")); // a function not supported
        Assert.Null(Calc("A1*2", cells));       // text in arithmetic (#VALUE!)
        Assert.Null(Calc("1/0"));               // #DIV/0!
        Assert.Null(Calc("B1+1", null, new() { ["B1"] = "Z100+B1" })); // circular
        Assert.Null(Calc("SUM(1,"));            // broken
    }

    [Fact]
    public void A_sheet_with_formulas_but_no_saved_values_shows_them()
    {
        var sheet = One("""
            <sheetData>
              <row r="1"><c r="A1"><v>42.5</v></c><c r="B1"><v>60</v></c></row>
              <row r="2"><c r="A2" s="2"><f>SUM(A1:B1)</f></c><c r="B2" t="str"><f>"Σύνολο: "&amp;A2</f><v></v></c></row>
            </sheetData>
            """, styles: Styles);

        Assert.Equal("102,50", sheet.Rows[1][0]!.Text); // with its number format
        Assert.True(sheet.Rows[1][0]!.IsNumber);
        Assert.Equal("Σύνολο: 102,5", sheet.Rows[1][1]!.Text);
    }

    [Fact]
    public void Borders_are_kept_also_on_empty_cells()
    {
        const string bordered = """
            <fonts><font><sz val="11"/></font></fonts>
            <fills><fill><patternFill patternType="none"/></fill></fills>
            <borders>
              <border><left/><right/><top/><bottom/></border>
              <border><left style="thin"><color indexed="64"/></left><right style="thin"/><top style="thin"/>
                <bottom style="medium"><color rgb="FF1F4E78"/></bottom></border>
            </borders>
            <cellXfs><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/><xf numFmtId="0" fontId="0" fillId="0" borderId="1"/></cellXfs>
            """;
        var sheet = One("""
            <sheetData><row r="1">
              <c r="A1" s="1" t="inlineStr"><is><t>Σετ</t></is></c>
              <c r="B1" s="1"/>
              <c r="C1" s="0"/>
            </row></sheetData>
            """, styles: bordered);

        var borders = sheet.Rows[0][0]!.Borders!;
        Assert.Equal(new XlsxLine(1, 0x000000), borders.Left);
        Assert.Equal(new XlsxLine(2, 0x1F4E78), borders.Bottom);
        Assert.NotNull(sheet.Rows[0][1]!.Borders); // an empty box to fill in still shows
        Assert.Equal(2, sheet.ColumnCount);
    }
}
