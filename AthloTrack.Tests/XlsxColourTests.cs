using AthloTrack.Core.Files;

namespace AthloTrack.Tests;

/// <summary>«Αρχεία»: every way Excel colours a cell, not only the cell's own fill.</summary>
public sealed class XlsxColourTests : IDisposable
{
    private const uint Green = 0xC6EFCE, DarkGreen = 0x006100, Red = 0xFFC7CE;

    // dxf 0: Excel's «Πράσινο γέμισμα με σκούρο πράσινο κείμενο»; 1: the red one; 2: bold only.
    private const string Styles = """
        <fonts><font><sz val="11"/><color theme="1"/></font></fonts>
        <fills><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill>
          <fill><patternFill patternType="solid"><fgColor rgb="FFFFFF00"/></patternFill></fill>
          <fill><patternFill patternType="solid"><fgColor indexed="11"/></patternFill></fill>
          <fill><gradientFill degree="90"><stop position="0"><color rgb="FF92D050"/></stop><stop position="1"><color rgb="FFFFFFFF"/></stop></gradientFill></fill></fills>
        <borders><border/></borders>
        <cellXfs>
          <xf numFmtId="0" fontId="0" fillId="0" borderId="0"/><xf numFmtId="0" fontId="0" fillId="2" borderId="0"/>
          <xf numFmtId="0" fontId="0" fillId="3" borderId="0"/><xf numFmtId="0" fontId="0" fillId="4" borderId="0"/>
        </cellXfs>
        <dxfs>
          <dxf><font><color rgb="FF006100"/></font><fill><patternFill><bgColor rgb="FFC6EFCE"/></patternFill></fill></dxf>
          <dxf><font><color rgb="FF9C0006"/></font><fill><patternFill><bgColor rgb="FFFFC7CE"/></patternFill></fill></dxf>
          <dxf><font><b/></font></dxf>
        </dxfs>
        """;

    public void Dispose() => Formula.Now = () => DateTime.Now;

    /// <summary>One column of values (a number, or text) with rules on it.</summary>
    private static XlsxSheet Column(string rules, params object?[] values)
    {
        var rows = string.Concat(values.Select((v, i) => v switch
        {
            null => "",
            string s => $"<row r=\"{i + 1}\"><c r=\"A{i + 1}\" t=\"{(s.StartsWith('#') ? "e" : "str")}\"><v>{s}</v></c></row>",
            _ => $"<row r=\"{i + 1}\"><c r=\"A{i + 1}\"><v>{FormattableString.Invariant($"{v}")}</v></c></row>",
        }));
        return Read($"<sheetData>{rows}</sheetData>{rules}");
    }

    private static XlsxSheet Read(string body, string styles = Styles) =>
        XlsxReader.Read(XlsxReaderTests.Build([("Φ", body, false)], styles: styles)).Sheets.Single();

    private static string Rule(string attributes, string inside = "", string sqref = "A1:A10") =>
        $"<conditionalFormatting sqref=\"{sqref}\"><cfRule priority=\"1\" dxfId=\"0\" {attributes}>{inside}</cfRule></conditionalFormatting>";

    /// <summary>The 1-based rows shown green.</summary>
    private static int[] Greens(XlsxSheet s) =>
        Enumerable.Range(0, s.Rows.Count).Where(r => s.Rows[r][0]?.Fill == Green).Select(r => r + 1).ToArray();

    [Theory]
    [InlineData("greaterThan", "<formula>50</formula>", new[] { 3 })]
    [InlineData("greaterThanOrEqual", "<formula>50</formula>", new[] { 2, 3 })]
    [InlineData("lessThan", "<formula>50</formula>", new[] { 1 })]
    [InlineData("equal", "<formula>$A$2</formula>", new[] { 2 })]
    [InlineData("notEqual", "<formula>50</formula>", new[] { 1, 3 })]
    [InlineData("between", "<formula>40</formula><formula>60</formula>", new[] { 1, 2 })]
    [InlineData("notBetween", "<formula>45</formula><formula>55</formula>", new[] { 1, 3 })]
    public void A_rule_on_the_value(string op, string formulas, int[] green)
    {
        var sheet = Column(Rule($"type=\"cellIs\" operator=\"{op}\"", formulas), 40, 50, 70);

        Assert.Equal(green, Greens(sheet));
        Assert.Equal(DarkGreen, sheet.Rows[green[0] - 1][0]!.Color);
    }

    [Theory]
    [InlineData("type=\"containsText\" operator=\"containsText\" text=\"ναι\"", new[] { 1, 2 })]
    [InlineData("type=\"notContainsText\" operator=\"notContains\" text=\"ναι\"", new[] { 3 })]
    [InlineData("type=\"beginsWith\" operator=\"beginsWith\" text=\"Ναι\"", new[] { 1 })]
    [InlineData("type=\"endsWith\" operator=\"endsWith\" text=\"ναι\"", new[] { 1, 2 })]
    public void A_rule_on_the_text(string rule, int[] green) =>
        Assert.Equal(green, Greens(Column(Rule(rule), "ΝΑΙ", "Μάλλον ναι", "Όχι")));

    [Fact]
    public void Equal_to_a_word() =>
        Assert.Equal([1, 3], Greens(Column(Rule("type=\"cellIs\" operator=\"equal\"", "<formula>\"Ναι\"</formula>"), "Ναι", "Όχι", "ναι")));

    [Fact]
    public void Blanks_errors_duplicates_top_and_average()
    {
        Assert.Equal([2], Greens(Column(Rule("type=\"containsBlanks\""), 1, null, 3)));
        Assert.Equal([2], Greens(Column(Rule("type=\"containsErrors\""), 1, "#N/A", 3)));
        Assert.Equal([1, 3], Greens(Column(Rule("type=\"duplicateValues\""), "Α", "Β", "α", null)));
        Assert.Equal([2], Greens(Column(Rule("type=\"uniqueValues\""), "Α", "Β", "α")));
        Assert.Equal([2, 4], Greens(Column(Rule("type=\"top10\" rank=\"2\""), 1, 9, 3, 7)));
        Assert.Equal([1], Greens(Column(Rule("type=\"top10\" rank=\"1\" bottom=\"1\""), 1, 9, 3, 7)));
        Assert.Equal([2, 4], Greens(Column(Rule("type=\"top10\" rank=\"50\" percent=\"1\""), 1, 9, 3, 7)));
        Assert.Equal([2, 4], Greens(Column(Rule("type=\"aboveAverage\""), 1, 9, 3, 7)));
        Assert.Equal([1, 3], Greens(Column(Rule("type=\"aboveAverage\" aboveAverage=\"0\""), 1, 9, 3, 7)));
    }

    [Fact]
    public void A_formula_moves_with_the_cell()
    {
        // «=$B1="✓"» over A1:B3: the whole row turns green.
        var sheet = Read("""
            <sheetData>
              <row r="1"><c r="A1"><v>1</v></c><c r="B1" t="str"><v>✓</v></c></row>
              <row r="2"><c r="A2"><v>2</v></c></row>
              <row r="3"><c r="A3"><v>3</v></c><c r="B3" t="str"><v>✓</v></c></row>
            </sheetData>
            """ + Rule("type=\"expression\"", "<formula>$B1=\"✓\"</formula>", "A1:B3"));

        Assert.Equal([1, 3], Greens(sheet));
        Assert.Equal(Green, sheet.Rows[0][1]!.Fill);
        Assert.Null(sheet.Rows[1][1]);
    }

    [Theory]
    [InlineData("MOD(ROW(),2)=0", new[] { 2 })]
    [InlineData("AND(ISNUMBER(A1),A1&gt;=20)", new[] { 2, 3 })]
    [InlineData("COUNTIF($A$1:$A$3,\"&gt;\"&amp;A1)=0", new[] { 3 })]
    [InlineData("A1=MAX($A$1:$A$3)", new[] { 3 })]
    [InlineData("NOT(ISERROR(SEARCH(\"2\",A1)))", new[] { 2 })]
    [InlineData("IFERROR(A1/0,1)=1", new[] { 1, 2, 3 })]
    [InlineData("Φύλλο2!A1&gt;0", new int[0])]    // another sheet: skipped, not guessed
    [InlineData("VLOOKUP(A1,B1:C3,2)", new int[0])]
    public void Formulas_coaches_use(string formula, int[] green) =>
        Assert.Equal(green, Greens(Column(Rule("type=\"expression\"", $"<formula>{formula}</formula>"), 10, 20, 30)));

    [Fact]
    public void Dates()
    {
        Formula.Now = () => new DateTime(2026, 12, 17); // a Thursday; Excel day 46373
        Assert.Equal([2], Greens(Column(Rule("type=\"timePeriod\" timePeriod=\"today\""), 46372, 46373, 46374)));
        Assert.Equal([1, 2, 3], Greens(Column(Rule("type=\"timePeriod\" timePeriod=\"thisWeek\""), 46372, 46373, 46374, 46376)));
        Assert.Equal([1], Greens(Column(Rule("type=\"cellIs\" operator=\"lessThan\"", "<formula>TODAY()</formula>"), 46372, 46373, 46374)));
    }

    [Fact]
    public void The_first_rule_wins_and_stop_if_true_stops()
    {
        const string two = """
            <conditionalFormatting sqref="A1:A3">
              <cfRule type="cellIs" dxfId="1" priority="2" operator="greaterThan"><formula>5</formula></cfRule>
              <cfRule type="cellIs" dxfId="0" priority="1" operator="greaterThan"><formula>20</formula></cfRule>
              <cfRule type="cellIs" dxfId="2" priority="3" operator="greaterThan"><formula>1</formula></cfRule>
            </conditionalFormatting>
            """;
        var sheet = Column(two, 3, 10, 30);
        Assert.Equal([null, Red, Green], sheet.Rows.Select(r => r[0]!.Fill));
        Assert.True(sheet.Rows[2][0]!.Bold); // a later rule still adds what the first didn't set

        sheet = Column(two.Replace("priority=\"1\"", "priority=\"1\" stopIfTrue=\"1\""), 3, 10, 30);
        Assert.False(sheet.Rows[2][0]!.Bold);
    }

    [Fact]
    public void A_rule_goes_over_the_cells_own_fill()
    {
        var sheet = Read("<sheetData><row r=\"1\"><c r=\"A1\" s=\"1\"><v>9</v></c><c r=\"B1\" s=\"1\"><v>1</v></c></row></sheetData>"
            + Rule("type=\"cellIs\" operator=\"greaterThan\"", "<formula>5</formula>", "A1:B1"));
        Assert.Equal([Green, 0xFFFF00u], sheet.Rows[0].Select(c => c!.Fill!.Value));
    }

    [Fact]
    public void A_colour_scale()
    {
        var sheet = Column("""
            <conditionalFormatting sqref="A1:A3"><cfRule type="colorScale" priority="1"><colorScale>
              <cfvo type="min"/><cfvo type="max"/><color rgb="FFFFFFFF"/><color rgb="FF00FF00"/></colorScale></cfRule></conditionalFormatting>
            """, 0, 50, 100);
        Assert.Equal([0xFFFFFFu, 0x80FF80u, 0x00FF00u], sheet.Rows.Select(r => r[0]!.Fill!.Value));
    }

    [Fact]
    public void A_rule_kept_in_the_files_newer_part()
    {
        var sheet = Column("""
            <extLst><ext uri="{78C0D931-6437-407d-A8EE-F0AAD7539E65}" xmlns:x14="http://schemas.microsoft.com/office/spreadsheetml/2009/9/main">
              <x14:conditionalFormattings><x14:conditionalFormatting xmlns:xm="http://schemas.microsoft.com/office/excel/2006/main">
                <x14:cfRule type="cellIs" priority="1" operator="greaterThan"><xm:f>5</xm:f>
                  <x14:dxf><fill><patternFill><bgColor rgb="FFC6EFCE"/></patternFill></fill></x14:dxf></x14:cfRule>
                <xm:sqref>A1:A3</xm:sqref></x14:conditionalFormatting></x14:conditionalFormattings></ext></extLst>
            """, 3, 10);
        Assert.Equal([2], Greens(sheet));
    }

    [Fact]
    public void Whole_rows_and_columns_gradients_and_the_files_own_palette()
    {
        var sheet = Read("""
            <cols><col min="2" max="2" width="9" style="1"/></cols>
            <sheetData>
              <row r="1"><c r="A1"><v>1</v></c><c r="B1" s="0"/><c r="C1" s="3"/></row>
              <row r="2" s="2" customFormat="1"><c r="A2"><v>1</v></c></row>
              <row r="3"><c r="A3"><v>1</v></c></row>
            </sheetData>
            """, Styles + "<colors><indexedColors>" + string.Concat(Enumerable.Range(0, 64).Select(i => $"<rgbColor rgb=\"00{(i == 11 ? "339966" : "010101")}\"/>")) + "</indexedColors></colors>");

        Assert.Null(sheet.Rows[0][1]);                         // listed without a format: not the column's
        Assert.Equal(0x92D050u, sheet.Rows[0][2]!.Fill);       // a gradient: its first colour
        Assert.Equal(0x339966u, sheet.Rows[1][1]!.Fill);       // the row goes before the column; the file's own green
        Assert.Equal(0xFFFF00u, sheet.Rows[2][1]!.Fill);       // the column
    }

    [Fact]
    public void A_number_formats_colour()
    {
        const string formats = """
            <numFmts><numFmt numFmtId="170" formatCode="[Green]0;[Red]-0"/><numFmt numFmtId="171" formatCode="[&gt;=50][Color10]0;[Red]0"/></numFmts>
            <cellXfs><xf numFmtId="0"/><xf numFmtId="170"/><xf numFmtId="171"/></cellXfs>
            """;
        var sheet = Read("""
            <sheetData><row r="1"><c r="A1" s="1"><v>5</v></c><c r="B1" s="1"><v>-5</v></c><c r="C1" s="2"><v>60</v></c><c r="D1" s="2"><v>40</v></c></row></sheetData>
            """, formats);
        Assert.Equal([0x00FF00u, 0xFF0000u, 0x008000u, 0xFF0000u], sheet.Rows[0].Select(c => c!.Color!.Value));
        Assert.Equal("60", sheet.Rows[0][2]!.Text);
    }

    private static XlsxSheet Table(string style, string styles = Styles, string flags = "showFirstColumn=\"0\" showRowStripes=\"1\"") =>
        XlsxReader.Read(XlsxReaderTests.Build([("Φ", """
            <sheetData>
              <row r="1"><c r="A1" t="str"><v>Άσκηση</v></c><c r="B1" t="str"><v>Κιλά</v></c></row>
              <row r="2"><c r="A2" t="str"><v>Πιέσεις</v></c><c r="B2"><v>40</v></c></row>
              <row r="3"><c r="A3" t="str"><v>Έλξεις</v></c><c r="B3" s="1"><v>50</v></c></row>
              <row r="4"><c r="A4" t="str"><v>Άρσεις</v></c></row>
            </sheetData><tableParts count="1"><tablePart r:id="rId1"/></tableParts>
            """, false)], styles: styles, extra: new()
        {
            ["xl/worksheets/_rels/sheet1.xml.rels"] = "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"t\" Target=\"../tables/table1.xml\"/></Relationships>",
            ["xl/tables/table1.xml"] = $"<table xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" id=\"1\" ref=\"A1:B4\"><tableStyleInfo name=\"{style}\" {flags}/></table>",
        })).Sheets.Single();

    [Fact]
    public void A_table_style_colours_the_header_and_every_other_row()
    {
        var sheet = Table("TableStyleMedium7"); // accent 6: green (70AD47 in the default theme)

        Assert.Equal((0x70AD47u, 0xFFFFFFu, true), (sheet.Rows[0][0]!.Fill!.Value, sheet.Rows[0][0]!.Color!.Value, sheet.Rows[0][0]!.Bold));
        Assert.Equal(0xE2F0D9u, sheet.Rows[1][0]!.Fill);       // Excel's own rounding gives E2EFDA
        Assert.Null(sheet.Rows[2][0]!.Fill);
        Assert.Equal(0xFFFF00u, sheet.Rows[2][1]!.Fill);       // the cell's own colour stays
        Assert.Equal(0xE2F0D9u, sheet.Rows[3][1]!.Fill);       // an empty cell of the table too
    }

    [Fact]
    public void Every_built_in_table_style_is_known_and_the_files_own_too()
    {
        foreach (var name in Enumerable.Range(1, 21).Select(i => $"Light{i}").Concat(Enumerable.Range(1, 28).Select(i => $"Medium{i}"))
                     .Concat(Enumerable.Range(1, 11).Select(i => $"Dark{i}")))
            Assert.True(Table("TableStyle" + name).Rows[0][0]!.Bold, name); // all of them have a bold header
        Assert.Null(Table("TableStyleMedium99").Rows[0][0]!.Fill);

        var own = Table("Δικό μου", Styles + "<tableStyles><tableStyle name=\"Δικό μου\"><tableStyleElement type=\"firstRowStripe\" dxfId=\"0\"/><tableStyleElement type=\"headerRow\" dxfId=\"1\"/></tableStyle></tableStyles>");
        Assert.Equal([Red, Green, null, Green], own.Rows.Select(r => r[0]!.Fill));
    }

    [Fact]
    public void Data_bars_and_icons_leave_the_cell_as_it_is()
    {
        var sheet = Column("<conditionalFormatting sqref=\"A1:A2\"><cfRule type=\"dataBar\" priority=\"1\"><dataBar><cfvo type=\"min\"/><cfvo type=\"max\"/><color rgb=\"FF638EC6\"/></dataBar></cfRule></conditionalFormatting>", 1, 2);
        Assert.All(sheet.Rows, r => Assert.Null(r[0]!.Fill));
    }
}
