namespace aLX.IA.Files;

public sealed record FileTargetInfo(string Target, string? Description);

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
