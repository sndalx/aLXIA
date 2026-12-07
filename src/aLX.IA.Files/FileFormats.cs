using System.IO.Compression;

namespace aLX.IA.Files;

internal enum FileFormat
{
    Unknown,
    Pdf,
    Spreadsheet,
    WordDocument,
    Png,
    Jpeg,
    Gif,
    Webp,
    Bmp,
    Tiff,
}

/// <summary>
/// Recognizes a file by its content, never by its extension: the extension is a hint the file
/// can lie about.
/// </summary>
internal static class FileFormats
{
    private const int HeaderBytes = 16;

    public static async Task<FileFormat> DetectAsync(FileStream stream, CancellationToken cancellationToken)
    {
        var header = new byte[HeaderBytes];
        stream.Position = 0;
        var read = await stream.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false, cancellationToken)
            .ConfigureAwait(false);
        stream.Position = 0;

        var format = Detect(header.AsSpan(0, read));
        if (format != FileFormat.Unknown || !header.AsSpan(0, read).StartsWith("PK\u0003\u0004"u8))
        {
            return format;
        }

        // A zip: Office Open XML documents are told apart by what they contain.
        try
        {
            await using var zip = await ZipArchive.CreateAsync(stream, ZipArchiveMode.Read, leaveOpen: true, entryNameEncoding: null, cancellationToken)
                .ConfigureAwait(false);
            return zip.Entries.Any(e => e.FullName.StartsWith("xl/", StringComparison.Ordinal)) ? FileFormat.Spreadsheet
                : zip.Entries.Any(e => e.FullName.StartsWith("word/", StringComparison.Ordinal)) ? FileFormat.WordDocument
                : FileFormat.Unknown;
        }
        catch (InvalidDataException)
        {
            return FileFormat.Unknown;
        }
        finally
        {
            stream.Position = 0;
        }
    }

    public static FileFormat Detect(ReadOnlySpan<byte> header) => header switch
    {
        _ when header.StartsWith("%PDF-"u8) => FileFormat.Pdf,
        _ when header.StartsWith<byte>([0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A]) => FileFormat.Png,
        _ when header.StartsWith<byte>([0xFF, 0xD8, 0xFF]) => FileFormat.Jpeg,
        _ when header.StartsWith("GIF87a"u8) || header.StartsWith("GIF89a"u8) => FileFormat.Gif,
        _ when header.Length >= 12 && header.StartsWith("RIFF"u8) && header[8..12].SequenceEqual("WEBP"u8) => FileFormat.Webp,
        _ when header.StartsWith("BM"u8) => FileFormat.Bmp,
        _ when header.StartsWith<byte>([0x49, 0x49, 0x2A, 0x00])
            || header.StartsWith<byte>([0x4D, 0x4D, 0x00, 0x2A]) => FileFormat.Tiff,

        // OLE compound file: the old .xls (and .doc; the reader tells them apart and fails on the latter).
        _ when header.StartsWith<byte>([0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1]) => FileFormat.Spreadsheet,
        _ => FileFormat.Unknown,
    };

    public static string? ImageMediaType(FileFormat format) => format switch
    {
        FileFormat.Png => "image/png",
        FileFormat.Jpeg => "image/jpeg",
        FileFormat.Gif => "image/gif",
        FileFormat.Webp => "image/webp",
        _ => null,
    };
}
