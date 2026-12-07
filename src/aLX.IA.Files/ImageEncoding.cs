using SkiaSharp;

namespace aLX.IA.Files;

/// <param name="Resized">True when the image was scaled down or converted to be sent.</param>
internal sealed record PreparedImage(byte[] Data, string MediaType, int Width, int Height, bool Resized);

/// <summary>
/// Gets an image ready for a vision model: a format every provider accepts (PNG, JPEG, GIF, WebP),
/// no side longer than the limit and no more bytes than the limit. An image that already fits is
/// sent as it is, byte for byte.
/// </summary>
internal static class ImageEncoding
{
    private const int JpegQuality = 85;

    /// <summary>Returns null when the bytes cannot be decoded as an image.</summary>
    public static PreparedImage? Prepare(byte[] source, FileFormat format, int maxDimension, int maxBytes)
    {
        using var data = SKData.CreateCopy(source);
        using var codec = SKCodec.Create(data);
        if (codec is null)
        {
            return null;
        }

        var (width, height) = (codec.Info.Width, codec.Info.Height);
        if (FileFormats.ImageMediaType(format) is { } mediaType
            && Math.Max(width, height) <= maxDimension
            && source.Length <= maxBytes)
        {
            return new PreparedImage(source, mediaType, width, height, Resized: false);
        }

        using var bitmap = SKBitmap.Decode(codec);
        return bitmap is null ? null : Encode(bitmap, maxDimension, preferJpeg: format == FileFormat.Jpeg);
    }

    /// <summary>
    /// Scales the bitmap down to <paramref name="maxDimension"/> and encodes it: PNG keeps text
    /// sharp, JPEG when the source was a photo or the PNG turns out too heavy.
    /// </summary>
    public static PreparedImage Encode(SKBitmap bitmap, int maxDimension, bool preferJpeg)
    {
        var scale = Math.Min(1.0, maxDimension / (double)Math.Max(bitmap.Width, bitmap.Height));
        var width = Math.Max(1, (int)Math.Round(bitmap.Width * scale));
        var height = Math.Max(1, (int)Math.Round(bitmap.Height * scale));

        using var scaled = scale < 1.0
            ? bitmap.Resize(new SKImageInfo(width, height), new SKSamplingOptions(SKCubicResampler.Mitchell))
            : null;
        using var image = SKImage.FromBitmap(scaled ?? bitmap);

        return preferJpeg
            ? new PreparedImage(Bytes(image, SKEncodedImageFormat.Jpeg, JpegQuality), "image/jpeg", width, height, Resized: true)
            : new PreparedImage(Bytes(image, SKEncodedImageFormat.Png, 100), "image/png", width, height, Resized: true);
    }

    /// <summary>The same image as JPEG, for when the PNG is over the byte limit.</summary>
    public static PreparedImage AsJpeg(PreparedImage image)
    {
        using var bitmap = SKBitmap.Decode(image.Data);
        using var encoded = SKImage.FromBitmap(bitmap);
        return image with { Data = Bytes(encoded, SKEncodedImageFormat.Jpeg, JpegQuality), MediaType = "image/jpeg" };
    }

    private static byte[] Bytes(SKImage image, SKEncodedImageFormat format, int quality)
    {
        using var encoded = image.Encode(format, quality);
        return encoded.ToArray();
    }
}
