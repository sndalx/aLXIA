namespace aLX.IA.Files;

/// <param name="IgnoredNames">Names this target leaves out unless a call asks for them, or null if none.</param>
public sealed record FileTargetInfo(string Target, string? Description, IReadOnlyList<string>? IgnoredNames = null);

public sealed record FileTargetList(IReadOnlyList<FileTargetInfo> Targets);

/// <param name="Name">Name of the entry inside the listed folder.</param>
/// <param name="Type"><c>dir</c> or <c>file</c>.</param>
/// <param name="Size">Size in bytes, for files.</param>
/// <param name="Modified">Last write time in UTC.</param>
public sealed record FileEntry(string Name, string Type, long? Size, DateTimeOffset Modified);

public sealed record FileListing(string Target, string Path, IReadOnlyList<FileEntry> Entries, bool Truncated)
    : IBoundedResult
{
    public int? ItemCount => Entries.Count;
}

/// <param name="StartLine">Number of the first line returned, starting at 1.</param>
/// <param name="LineCount">Number of lines returned.</param>
/// <param name="NextLine">Line to ask for to keep reading, when the content was cut.</param>
public sealed record FileContent(
    string Target,
    string Path,
    int StartLine,
    int LineCount,
    bool Truncated,
    int? NextLine,
    string Text) : IBoundedResult
{
    public int? ItemCount => LineCount;
}

/// <param name="Extension">Extension in lower case with its dot, or an empty string for files without one.</param>
public sealed record ExtensionCount(string Extension, int Files, long Bytes);

/// <param name="Files">Paths of the files, relative to the target. Cut at a limit when <paramref name="Truncated"/> is true.</param>
/// <param name="FileCount">Number of files scanned, listed or not.</param>
/// <param name="TotalBytes">Size of the files scanned.</param>
/// <param name="Extensions">Files and bytes per extension, over every file scanned.</param>
/// <param name="Truncated">True when <paramref name="Files"/> does not list every file scanned.</param>
/// <param name="ScanComplete">False when the scan itself stopped at its limit, so the counts are partial.</param>
public sealed record FileTree(
    string Target,
    string Path,
    IReadOnlyList<string> Files,
    int FileCount,
    long TotalBytes,
    IReadOnlyList<ExtensionCount> Extensions,
    bool Truncated,
    bool ScanComplete) : IBoundedResult
{
    public int? ItemCount => FileCount;
}

public sealed record FileMatch(string Path, int Line, string Text);

/// <param name="FilesSearched">Number of files opened.</param>
/// <param name="Truncated">True when a limit stopped the search before it covered everything.</param>
public sealed record FileSearchResult(
    string Target,
    string Path,
    IReadOnlyList<FileMatch> Matches,
    int FilesSearched,
    bool Truncated) : IBoundedResult
{
    public int? ItemCount => Matches.Count;
}

/// <param name="Page">Page number, starting at 1.</param>
/// <param name="Text">Text extracted from the page, in reading order.</param>
/// <param name="HasText">False for a page with no text layer, such as a scanned page.</param>
public sealed record PdfPageText(int Page, string Text, bool HasText);

/// <param name="PageCount">Pages in the document.</param>
/// <param name="NextPage">Page to ask for to keep reading, when the pages were cut.</param>
public sealed record PdfContent(
    string Target,
    string Path,
    int PageCount,
    IReadOnlyList<PdfPageText> Pages,
    bool Truncated,
    int? NextPage) : IBoundedResult
{
    public int? ItemCount => Pages.Count;
}

/// <param name="Rows">Rows in the sheet, as the file declares them.</param>
public sealed record SheetInfo(string Name, int Rows);

/// <param name="Row">Row number in the sheet, starting at 1.</param>
/// <param name="Cells">Cell values as text, without the empty cells at the end of the row.</param>
public sealed record SheetRow(int Row, IReadOnlyList<string> Cells);

/// <param name="Sheets">Every sheet in the workbook.</param>
/// <param name="Sheet">The sheet these rows come from.</param>
/// <param name="NextRow">Row to ask for to keep reading, when the rows were cut.</param>
public sealed record SpreadsheetContent(
    string Target,
    string Path,
    IReadOnlyList<SheetInfo> Sheets,
    string Sheet,
    IReadOnlyList<SheetRow> Rows,
    bool Truncated,
    int? NextRow) : IBoundedResult
{
    public int? ItemCount => Rows.Count;
}
