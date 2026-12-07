namespace aLX.IA.Files;

/// <summary>A folder the model may read, known to it only by its alias.</summary>
public sealed class FileTarget
{
    /// <summary>Absolute path of the root folder. The model never sees it.</summary>
    public required string Root { get; set; }

    /// <summary>What the folder contains, shown to the model by <c>file_list_targets</c>.</summary>
    public string? Description { get; set; }

    /// <summary>
    /// Names this target leaves out of listings, trees and searches. Null uses
    /// <see cref="FilesSkillOptions.IgnoredNames"/>; an empty list ignores nothing.
    /// </summary>
    public List<string>? IgnoredNames { get; set; }
}

public sealed class FilesSkillOptions
{
    /// <summary>The allowed roots, by alias. Anything outside them does not exist for the model.</summary>
    public Dictionary<string, FileTarget> Targets { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Names that are never listed, read or searched, wherever they are. Simple patterns with
    /// <c>*</c> and <c>?</c>, matched against each segment of the path.
    /// </summary>
    public List<string> DeniedNames { get; } =
    [
        ".git", ".ssh", ".env", ".env.*", "*.pfx", "*.p12", "*.key", "*.pem", "*.kdbx",
        "id_rsa*", "id_ed25519*", "secrets.json", "appsettings.*.json",
    ];

    /// <summary>
    /// Names left out of listings, trees and searches, as the user configures them. Empty by
    /// default: the skill makes no assumption about what a folder contains. Unlike
    /// <see cref="DeniedNames"/>, ignored names can still be opened by exact path, and a call can
    /// include them with <c>includeIgnored</c>. A target can replace this list.
    /// </summary>
    public List<string> IgnoredNames { get; } = [];

    /// <summary>Most file paths one <c>file_tree</c> call lists. The counts cover every file scanned.</summary>
    public int MaxTreeFiles { get; set; } = 300;

    /// <summary>Most files one <c>file_tree</c> call scans.</summary>
    public int MaxTreeScannedFiles { get; set; } = 20_000;

    /// <summary>Most entries one <c>file_list</c> call returns.</summary>
    public int MaxEntries { get; set; } = 200;

    /// <summary>
    /// Most text, in UTF-8 bytes, one <c>file_read</c>, <c>file_read_pdf</c> or <c>file_read_sheet</c>
    /// call returns.
    /// </summary>
    public int MaxReadBytes { get; set; } = 32 * 1024;

    /// <summary>Most pages one <c>file_read_pdf</c> call returns.</summary>
    public int MaxPdfPages { get; set; } = 20;

    /// <summary>Most rows one <c>file_read_sheet</c> call returns.</summary>
    public int MaxSheetRows { get; set; } = 500;

    /// <summary>Most blocks (paragraphs and table rows) one <c>file_read_word</c> call returns.</summary>
    public int MaxWordBlocks { get; set; } = 500;

    /// <summary>
    /// Largest image <c>file_view_image</c> sends to the model. The default follows the per-image
    /// limit of the Claude API.
    /// </summary>
    public int MaxImageBytes { get; set; } = 5 * 1024 * 1024;

    /// <summary>
    /// Longest side, in pixels, of an image sent to the model. Bigger images and PDF pages are
    /// scaled down to it. The default is the size above which the Claude API scales images down
    /// itself; more pixels cost more tokens and more time on a local model.
    /// </summary>
    public int MaxImageDimension { get; set; } = 1568;

    /// <summary>Largest image file <c>file_view_image</c> opens, before reducing it.</summary>
    public long MaxImageFileBytes { get; set; } = 50 * 1024 * 1024;

    /// <summary>Most lines one <c>file_read</c> call returns.</summary>
    public int MaxReadLines { get; set; } = 400;

    /// <summary>Most matches one <c>file_search</c> call returns.</summary>
    public int MaxMatches { get; set; } = 50;

    /// <summary>Most files one <c>file_search</c> call opens.</summary>
    public int MaxSearchedFiles { get; set; } = 2_000;

    /// <summary>Text files bigger than this are skipped by <c>file_search</c>.</summary>
    public long MaxSearchedFileBytes { get; set; } = 2 * 1024 * 1024;

    /// <summary>
    /// PDF, spreadsheets and Word documents bigger than this are skipped by <c>file_search</c>.
    /// Higher than the text limit because most of a document's bytes are not text.
    /// </summary>
    public long MaxSearchedDocumentBytes { get; set; } = 20 * 1024 * 1024;

    /// <summary>Longest line fragment returned for a match.</summary>
    public int MaxMatchLineLength { get; set; } = 240;
}
