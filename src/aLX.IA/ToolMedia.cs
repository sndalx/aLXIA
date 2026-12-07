using System.Security.Cryptography;
using Microsoft.Extensions.AI;

namespace aLX.IA;

/// <summary>
/// Tool results that carry media for the model (an image) instead of data to serialize. A tool
/// returns them as <see cref="AIContent"/>: a <see cref="DataContent"/>, or a list that mixes
/// <see cref="TextContent"/> and <see cref="DataContent"/>.
/// </summary>
internal static class ToolMedia
{
    public static bool TryGet(object? result, out IList<AIContent> contents)
    {
        contents = result switch
        {
            DataContent data => [data],
            IEnumerable<AIContent> list when list.OfType<DataContent>().Any() => [.. list],
            _ => [],
        };

        return contents.Count > 0;
    }

    /// <summary>Size of the media, and a hash over the media and the text that goes with it.</summary>
    public static (int Bytes, string Sha256) Measure(IList<AIContent> contents)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var bytes = 0;

        foreach (var content in contents)
        {
            switch (content)
            {
                case DataContent data:
                    bytes += data.Data.Length;
                    hash.AppendData(data.Data.Span);
                    break;

                case TextContent text:
                    hash.AppendData(System.Text.Encoding.UTF8.GetBytes(text.Text));
                    break;
            }
        }

        return (bytes, Convert.ToHexStringLower(hash.GetHashAndReset()));
    }
}
