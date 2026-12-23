// Conversion of Word and Excel 97-2003 files. The desktop app converts them with Word, Excel or LibreOffice, which cannot run in a browser.
// Here, DocSharp (based on b2xtranslator) converts them to .docx and .xlsx in memory, and the app's own converter creates the PDF. This
// file also corrects content that DocSharp 0.21 omits or writes incorrectly.
using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using DocSharp.Binary.DocFileFormat;
using DocSharp.Binary.OpenXmlLib;
using DocSharp.Binary.OpenXmlLib.SpreadsheetML;
using DocSharp.Binary.OpenXmlLib.WordprocessingML;
using DocSharp.Binary.Spreadsheet.XlsFileFormat;
using DocSharp.Binary.Spreadsheet.XlsFileFormat.Records;
using DocSharp.Binary.StructuredStorage.Reader;

namespace KillerPDF.Web;

internal static class OldOffice
{
    /// <summary>Returns the document as a .docx or .xlsx package. Throws <see cref="InvalidDataException"/> if it cannot be read.</summary>
    internal static byte[] Modern(byte[] old, bool spreadsheet)
    {
        // DocSharp derives the names of package parts from the working directory, and truncates them if that is the root directory, which
        // is the default in a browser.
        if (Environment.CurrentDirectory.Length <= 1) Environment.CurrentDirectory = Path.GetTempPath();
        try
        {
            using var reader = new StructuredStorageReader(new MemoryStream(old, writable: false));
            return spreadsheet ? Workbook(reader) : Document(reader);
        }
        catch (Exception e) when (e is not (InvalidDataException or OutOfMemoryException))
        {
            // DocSharp reports Word 6, Excel 95 and earlier files with a specific message.
            throw new InvalidDataException(e.Message.Contains("unsupported application", StringComparison.Ordinal)
                ? $"The file is from {(spreadsheet ? "Excel" : "Word")} 95 or an earlier version, which cannot be read here."
                : $"The file is damaged, or is not a{(spreadsheet ? "n Excel" : " Word")} 97-2003 file.", e);
        }
    }

    private static InvalidDataException Locked() => new("The file is protected with a password. Save a copy without it and convert that.");

    // ---- Word ----
    private static byte[] Document(StructuredStorageReader reader)
    {
        TextOnly = false;
        // A flag in the file header indicates encryption.
        byte[] start = Head(reader, "WordDocument", 12);
        if ((BinaryPrimitives.ReadUInt16LittleEndian(start.AsSpan(10)) & 0x0100) != 0) throw Locked();
        var document = new WordDocument(reader);
        // Single-byte text is encoded as Windows-1252, but DocSharp decodes it as Latin-1, which loses dashes, curly quotes and the euro
        // sign.
        Encoding windows = Encoding.GetEncoding(1252);
        foreach (var piece in document.PieceTable.Pieces) if (piece.encoding.CodePage == 28591) piece.encoding = windows;
        for (int i = 0; i < document.Text.Count; i++) if (document.Text[i] is >= '\x80' and <= '\x9F') document.Text[i] = windows.GetString([(byte)document.Text[i]])[0];
        // "Fast save" can store text pieces out of order, but DocSharp searches them by file position. Sort them first.
        document.PieceTable.Pieces.Sort((a, b) => a.fc.CompareTo(b.fc));
        string text = PlainText(document);

        int found = 0;
        try
        {
            var made = new MemoryStream();
            using (var to = WordprocessingDocument.Create(made, WordprocessingDocumentType.Document)) DocSharp.Binary.WordprocessingMLMapping.Converter.Convert(document, to);
            byte[] whole = Change(made.ToArray(), archive =>
            {
                foreach (var part in archive.Entries.Where(e => e.FullName.StartsWith("word/", StringComparison.Ordinal) && e.FullName.EndsWith(".xml", StringComparison.Ordinal)).ToList())
                {
                    XDocument xml;
                    using (var from = part.Open()) xml = XDocument.Load(from, LoadOptions.PreserveWhitespace);
                    if (ShowFieldResults(xml)) Replace(part, xml.ToString(SaveOptions.DisableFormatting));
                    if (part.FullName == "word/document.xml") found = xml.Descendants().Where(e => e.Name.LocalName is "t" or "delText").Sum(e => Letters(e.Value));
                }
            });
            if (found >= Letters(text) * 0.9) return whole;
        }
        catch (Exception e) when (e is not OutOfMemoryException) { System.Diagnostics.Trace.WriteLine(e); }
        // The layout could not be read, or text was lost during conversion. Fall back to plain text.
        if (Letters(text) == 0) throw new InvalidDataException("The document's text cannot be read.");
        TextOnly = true;
        return PlainDocument(text);
    }

    /// <summary>True if the last document was converted as plain text without its layout.</summary>
    [ThreadStatic] internal static bool TextOnly;

    private static int Letters(string text) => text.Count(char.IsLetterOrDigit);

    /// <summary>Returns the main text of the document, one line per paragraph, without field codes.</summary>
    private static string PlainText(WordDocument document)
    {
        var text = new StringBuilder();
        var fields = new Stack<bool>();   // per open field: true once its code has ended
        foreach (char c in document.Text.Take(Math.Max(0, document.FIB.ccpText)))
            switch (c)
            {
                case '\x13': fields.Push(false); break;
                case '\x14' when fields.Count > 0: fields.Pop(); fields.Push(true); break;
                case '\x15' when fields.Count > 0: fields.Pop(); break;
                case var _ when !fields.All(result => result): break;
                case '\r' or '\v' or '\f' or '\x0E': text.Append('\n'); break;
                case '\a' or '\t': text.Append('\t'); break;   // end of a table cell
                case '\x1E': text.Append('-'); break;           // non-breaking hyphen
                default: if (c >= ' ' && System.Xml.XmlConvert.IsXmlChar(c)) text.Append(c); break;
            }
        return text.ToString();
    }

    private static byte[] PlainDocument(string text)
    {
        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        var body = new XElement(w + "body", text.TrimEnd('\n').Split('\n').Select(line => new XElement(w + "p", new XElement(w + "r",
            line.Split('\t').SelectMany((part, i) => i == 0 ? [Words(part)] : new[] { new XElement(w + "tab"), Words(part) })))));
        XElement Words(string part) => new(w + "t", new XAttribute(XNamespace.Xml + "space", "preserve"), part);
        var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            Add("[Content_Types].xml", """<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Override PartName="/word/document.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/></Types>""");
            Add("_rels/.rels", """<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="word/document.xml"/></Relationships>""");
            Add("word/document.xml", new XElement(w + "document", new XAttribute(XNamespace.Xmlns + "w", w), body).ToString(SaveOptions.DisableFormatting));
            void Add(string name, string content) { using var to = archive.CreateEntry(name).Open(); to.Write(Encoding.UTF8.GetBytes(content)); }
        }
        return stream.ToArray();
    }

    /// <summary>DocSharp writes field results, such as link text and dates, as field codes, and does the same with all text after an
    /// embedded object. Only runs between "begin" and "separate" are field codes. This method restores the others to normal text.</summary>
    private static bool ShowFieldResults(XDocument xml)
    {
        bool changed = false;
        var fields = new Stack<bool>();   // per open field: true once its code has ended
        XElement? embeds = null;          // the run that contains an embedded object, followed by the object's field code
        foreach (var element in xml.Descendants().ToList())
        {
            if (element.Name.LocalName == "object") embeds = element.Parent;
            else if (element.Name.LocalName == "fldChar")
                switch (element.Attributes().FirstOrDefault(a => a.Name.LocalName == "fldCharType")?.Value)
                {
                    case "begin": fields.Push(false); break;
                    case "separate" when fields.Count > 0: fields.Pop(); fields.Push(true); break;
                    case "end" when fields.Count > 0: fields.Pop(); break;
                    default: element.Remove(); changed = true; break;   // the matching "begin" was removed with the object
                }
            else if (element.Name.LocalName == "instrText" && element.Parent != embeds && fields.All(result => result)) { element.Name = element.Name.Namespace + "t"; changed = true; }
        }
        return changed;
    }

    // ---- Excel ----
    private static byte[] Workbook(StructuredStorageReader reader)
    {
        XlsDocument workbook;
        try { workbook = new XlsDocument(reader); }
        catch (ExtractorException e) when (e.Message.Contains("encrypted", StringComparison.OrdinalIgnoreCase)) { throw Locked(); }
        // When the "not set" flag is present, the accompanying values are undefined.
        foreach (var sheet in workbook.WorkBookData.boundSheetDataList.OfType<WorkSheetData>())
            if (sheet.PageSetup is { fNoPls: true } setup) (setup.iScale, setup.fNoOrient) = (100, true);

        var made = new MemoryStream();
        using (var to = SpreadsheetDocument.Create(made, SpreadsheetDocumentType.Workbook)) DocSharp.Binary.SpreadsheetMLMapping.Converter.Convert(workbook, to);

        byte[] stream = Head(reader, "Workbook", int.MaxValue);
        int first = workbook.WorkBookData.styleData.XFCellStyleDataList.Count;   // style formats precede cell formats
        var sheets = new Dictionary<string, BoundSheet8>(StringComparer.Ordinal);
        foreach (var sheet in workbook.WorkBookData.boundSheetDataList) sheets[sheet.boundsheetRecord.stName.Value] = sheet.boundsheetRecord;
        return Change(made.ToArray(), archive =>
        {
            if (archive.GetEntry("xl/workbook.xml") is not { } part || archive.GetEntry("xl/_rels/workbook.xml.rels") is not { } links) throw new InvalidDataException("The workbook cannot be read.");
            XDocument book, rels;
            using (var from = part.Open()) book = XDocument.Load(from);
            using (var from = links.Open()) rels = XDocument.Load(from);
            // Print areas that refer to other workbooks use the same name and would override the workbook's own.
            book.Descendants().Where(e => e.Name.LocalName == "definedName" && (string?)e.Attribute("name") == "_xlnm.Print_Area" && e.Value.Contains('[')).ToList().ForEach(e => e.Remove());
            int index = -1;
            foreach (var element in book.Descendants().Where(e => e.Name.LocalName == "sheet"))
            {
                index++;
                if (!sheets.TryGetValue((string?)element.Attribute("name") ?? "", out var sheet)) continue;
                if (sheet.hsState != BoundSheet8.HiddenState.Visible) element.SetAttributeValue("state", "hidden");
                string? id = element.Attributes().FirstOrDefault(a => a.Name.LocalName == "id")?.Value;
                string? target = rels.Descendants().FirstOrDefault(e => (string?)e.Attribute("Id") == id)?.Attribute("Target")?.Value;
                if (target is null || !target.Contains("worksheets/", StringComparison.Ordinal)) continue;
                if (archive.GetEntry(target.StartsWith('/') ? target[1..] : "xl/" + target) is not { } cells) throw new InvalidDataException("A sheet of the workbook cannot be read.");
                var read = new OldSheet(stream, sheet.lbPlyPos, first);
                string text;
                using (var from = new StreamReader(cells.Open())) text = from.ReadToEnd();
                text = Swap(Swap(text, "mergeCells", ""), "sheetData", read.Cells + read.Merged);
                int at = text.IndexOf("<worksheet", StringComparison.Ordinal);
                if (read.FitsPage && at >= 0 && !text.Contains("<sheetPr", StringComparison.Ordinal) && (at = text.IndexOf('>', at)) > 0)
                    text = text.Insert(at + 1, "<sheetPr><pageSetUpPr fitToPage=\"1\"/></sheetPr>");
                if (read.Breaks.Length > 0) text = text.Insert(text.LastIndexOf("</worksheet>", StringComparison.Ordinal), read.Breaks);
                Replace(cells, text);
                // Limit print areas that cover whole columns or the whole sheet to the used range. Otherwise they produce thousands of
                // empty pages.
                foreach (var area in book.Descendants().Where(e => e.Name.LocalName == "definedName" && (string?)e.Attribute("name") == "_xlnm.Print_Area" && (string?)e.Attribute("localSheetId") == index.ToString()))
                    area.Value = area.Value.Replace("$65536", "$" + Math.Max(1, read.LastRow), StringComparison.Ordinal).Replace("$IV$", "$" + OldSheet.Letters(Math.Max(0, read.LastColumn)) + "$", StringComparison.Ordinal);
            }
            Replace(part, book.ToString(SaveOptions.DisableFormatting));
        });
    }

    /// <summary>Replaces an element wherever it occurs.</summary>
    private static string Swap(string xml, string name, string with)
    {
        int start = xml.IndexOf("<" + name, StringComparison.Ordinal), end = start < 0 ? -1 : xml.IndexOf('>', start);
        if (end < 0) return xml;
        if (xml[end - 1] != '/') { int close = xml.IndexOf("</" + name + ">", end, StringComparison.Ordinal); if (close < 0) return xml; end = close + name.Length + 2; }
        return string.Concat(xml.AsSpan(0, start), with, xml.AsSpan(end + 1));
    }

    // ---- Shared helpers ----
    private static byte[] Head(StructuredStorageReader reader, string name, int count)
    {
        var stream = reader.GetStream(name);
        byte[] bytes = new byte[(int)Math.Min(count, stream.Length)];
        stream.Read(bytes, 0, bytes.Length, 0);
        return bytes;
    }

    private static byte[] Change(byte[] package, Action<ZipArchive> change)
    {
        var stream = new MemoryStream();
        stream.Write(package);
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Update, leaveOpen: true)) change(archive);
        return stream.ToArray();
    }

    private static void Replace(ZipArchiveEntry part, string text)
    {
        using var to = part.Open();
        to.SetLength(0);
        to.Write(Encoding.UTF8.GetBytes(text));
    }
}
