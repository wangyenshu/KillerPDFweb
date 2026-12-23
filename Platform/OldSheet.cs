// Reads the cells, rows and merged areas of an .xls worksheet from its BIFF8 records ([MS-XLS]) and writes them as .xlsx XML. This replaces
// DocSharp's cell output, which omits label, Boolean and error cells and stops at the first unsupported record, losing data without an
// error.
using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Xml;

namespace KillerPDF.Web;

internal sealed class OldSheet
{
    private sealed class Row { internal string About = ""; internal readonly SortedDictionary<int, string> Cells = []; }

    private readonly SortedDictionary<int, Row> _rows = [];
    private readonly StringBuilder _merged = new(), _rowBreaks = new(), _columnBreaks = new();
    private readonly byte[] _book;
    private readonly int _firstFormat;

    /// <summary>Whether the sheet is set to fit a number of pages when printed.</summary>
    internal bool FitsPage { get; private set; }
    /// <summary>The last used row (one-based) and the last used column (zero-based).</summary>
    internal int LastRow { get; private set; }
    internal int LastColumn { get; private set; } = -1;

    internal string Merged => _merged.Length == 0 ? "" : $"<mergeCells>{_merged}</mergeCells>";
    internal string Breaks => (_rowBreaks.Length == 0 ? "" : $"<rowBreaks>{_rowBreaks}</rowBreaks>") + (_columnBreaks.Length == 0 ? "" : $"<colBreaks>{_columnBreaks}</colBreaks>");
    internal string Cells
    {
        get
        {
            var xml = new StringBuilder("<sheetData>");
            foreach (var (number, row) in _rows)
            {
                xml.Append(CultureInfo.InvariantCulture, $"<row r=\"{number + 1}\"{row.About}>");
                foreach (string cell in row.Cells.Values) xml.Append(cell);
                xml.Append("</row>");
            }
            return xml.Append("</sheetData>").ToString();
        }
    }

    internal OldSheet(byte[] book, uint start, int firstFormat)
    {
        (_book, _firstFormat) = (book, firstFormat);
        int depth = 0;
        (int Row, int Column, int Format) waiting = default;   // a formula whose string result follows in a separate record
        for (long at = start; at + 4 <= book.Length;)
        {
            int kind = U16((int)at), size = U16((int)at + 2), from = (int)at + 4;
            at += 4 + size;
            if (at > book.Length) break;
            if (kind == 0x0809) { depth++; continue; }              // BOF: the sheet, or an embedded chart
            if (kind == 0x000A) { if (--depth <= 0) break; continue; }
            if (depth != 1) continue;
            switch (kind)
            {
                case 0x0081 when size >= 2: FitsPage = (U16(from) & 0x0100) != 0; break;                                      // WSBOOL
                case 0x001B or 0x001A:                                                                                        // page breaks: rows, columns
                    for (int i = 0, count = size >= 2 ? U16(from) : 0; i < count && 2 + i * 6 + 6 <= size; i++)
                        (kind == 0x001B ? _rowBreaks : _columnBreaks).Append(CultureInfo.InvariantCulture, $"<brk id=\"{U16(from + 2 + i * 6)}\" man=\"1\"/>");
                    break;
                case 0x0208 when size >= 16: SetRow(U16(from), U16(from + 6), U16(from + 12), U16(from + 14)); break;         // ROW
                case 0x00FD when size >= 10: Put(from, "s", U32(from + 6).ToString(CultureInfo.InvariantCulture)); break;     // LABELSST
                case 0x0204 or 0x00D6 when size >= 9: Put(from, "str", Text(from + 6, (int)at, at)); break;                   // LABEL, RSTRING
                case 0x0203 when size >= 14: Put(from, null, Number(BinaryPrimitives.ReadDoubleLittleEndian(book.AsSpan(from + 6)))); break;
                case 0x027E when size >= 10: Put(from, null, Number(Packed(U32(from + 6)))); break;                           // RK
                case 0x00BD:                                                                                                  // MULRK
                    for (int i = 0, column = U16(from + 2); 4 + i * 6 + 6 <= size - 2; i++) Put(U16(from), column + i, U16(from + 4 + i * 6), null, Number(Packed(U32(from + 6 + i * 6))));
                    break;
                case 0x0205 when size >= 8: Put(from, book[from + 7] == 0 ? "b" : "e", book[from + 7] == 0 ? Bit(book[from + 6]) : Error(book[from + 6])); break;
                case 0x0201 when size >= 6: Put(from, null, null); break;                                                     // BLANK
                case 0x00BE:                                                                                                  // MULBLANK
                    for (int i = 0, column = U16(from + 2); 4 + i * 2 + 2 <= size - 2; i++) Put(U16(from), column + i, U16(from + 4 + i * 2), null, null);
                    break;
                case 0x0006 when size >= 14:                                                                                  // FORMULA, with its last result
                    if (U16(from + 12) != 0xFFFF) Put(from, null, Number(BinaryPrimitives.ReadDoubleLittleEndian(book.AsSpan(from + 6))));
                    else if (book[from + 6] == 1) Put(from, "b", Bit(book[from + 8]));
                    else if (book[from + 6] == 2) Put(from, "e", Error(book[from + 8]));
                    else { Put(from, null, null); waiting = (U16(from), U16(from + 2), U16(from + 4)); }
                    break;
                case 0x0207 when size >= 3: Put(waiting.Row, waiting.Column, waiting.Format, "str", Text(from, (int)at, at)); break;   // STRING
                case 0x00E5:                                                                                                  // MERGECELLS
                    for (int i = 0, count = size >= 2 ? U16(from) : 0; i < count && 2 + i * 8 + 8 <= size; i++)
                    {
                        int area = from + 2 + i * 8;
                        _merged.Append(CultureInfo.InvariantCulture, $"<mergeCell ref=\"{Letters(U16(area + 4))}{U16(area) + 1}:{Letters(U16(area + 6))}{U16(area + 2) + 1}\"/>");
                    }
                    break;
            }
        }
    }

    private int U16(int at) => BinaryPrimitives.ReadUInt16LittleEndian(_book.AsSpan(at));
    private uint U32(int at) => BinaryPrimitives.ReadUInt32LittleEndian(_book.AsSpan(at));
    private static string Bit(byte value) => value == 0 ? "0" : "1";
    private static string Error(byte code) => code switch { 0x00 => "#NULL!", 0x07 => "#DIV/0!", 0x0F => "#VALUE!", 0x17 => "#REF!", 0x1D => "#NAME?", 0x24 => "#NUM!", _ => "#N/A" };
    private static string? Number(double value) => double.IsFinite(value) ? value.ToString("R", CultureInfo.InvariantCulture) : null;
    /// <summary>Decodes a 4-byte RK value: the high bits of a double, or an integer, optionally multiplied by 100.</summary>
    private static double Packed(uint rk)
    {
        double value = (rk & 2) != 0 ? (int)rk >> 2 : BitConverter.Int64BitsToDouble((long)(rk & 0xFFFFFFFC) << 32);
        return (rk & 1) != 0 ? value / 100 : value;
    }

    private Row At(int row) => _rows.TryGetValue(row, out var known) ? known : _rows[row] = new();
    private string Style(int format) => format > 15 && format >= _firstFormat ? $" s=\"{format - _firstFormat}\"" : "";
    private void SetRow(int row, int height, int flags, int format)
    {
        var about = new StringBuilder();
        if ((height & 0x8000) == 0 && (height & 0x7FFF) > 0) about.Append(CultureInfo.InvariantCulture, $" ht=\"{(height & 0x7FFF) / 20.0}\"");
        if ((flags & 0x20) != 0) about.Append(" hidden=\"1\"");
        if ((flags & 0x40) != 0) about.Append(" customHeight=\"1\"");
        if ((flags & 0x80) != 0) about.Append(Style(format & 0x0FFF)).Append(" customFormat=\"1\"");
        At(row).About = about.ToString();
    }
    private void Put(int from, string? type, string? value) => Put(U16(from), U16(from + 2), U16(from + 4), type, value);
    private void Put(int row, int column, int format, string? type, string? value)
    {
        string name = Letters(column) + (row + 1).ToString(CultureInfo.InvariantCulture);
        At(row).Cells[column] = value is null ? $"<c r=\"{name}\"{Style(format)}/>" : $"<c r=\"{name}\"{Style(format)}{(type is null ? "" : $" t=\"{type}\"")}><v>{value}</v></c>";
        if (value is null) return;
        LastRow = Math.Max(LastRow, row + 1);
        LastColumn = Math.Max(LastColumn, column);
    }

    /// <summary>Reads a string: its length, a flag for one-byte or two-byte characters, and the characters, which can continue in CONTINUE
    /// records.</summary>
    private string Text(int at, int end, long next)
    {
        int left = U16(at);
        bool wide = (_book[at + 2] & 1) != 0;
        var text = new StringBuilder();
        for (at += 3; ;)
        {
            while (left > 0 && at + (wide ? 2 : 1) <= end)
            {
                char c = wide ? (char)U16(at) : (char)_book[at];
                at += wide ? 2 : 1; left--;
                text.Append(c);
            }
            if (left == 0 || next + 5 > _book.Length || U16((int)next) != 0x003C) break;   // CONTINUE
            at = (int)next + 4; end = Math.Min(_book.Length, at + U16((int)next + 2)); next = end;
            wide = (_book[at++] & 1) != 0;
        }
        // Omit characters that are not valid in XML, including unpaired surrogates.
        var clean = new StringBuilder();
        for (int i = 0; i < text.Length; i++)
            if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])) clean.Append(text[i]).Append(text[++i]);
            else if (XmlConvert.IsXmlChar(text[i])) clean.Append(text[i] switch { '&' => "&amp;", '<' => "&lt;", '>' => "&gt;", '\r' => "&#13;", var c => c.ToString() });
        return clean.ToString();
    }

    internal static string Letters(int column)
    {
        string name = "";
        for (int left = column + 1; left > 0; left = (left - 1) / 26) name = (char)('A' + (left - 1) % 26) + name;
        return name;
    }
}
