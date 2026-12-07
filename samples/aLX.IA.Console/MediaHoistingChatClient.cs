using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;

namespace aLX.IA.ConsoleHost;

/// <summary>
/// Moves images returned by tools out of the tool result and into a user message right after it.
/// Not every provider accepts images inside a tool result, but all the vision models accept them
/// in a user message. It rewrites only what is sent; the conversation history is left as it is.
/// </summary>
internal sealed class MediaHoistingChatClient(IChatClient inner) : DelegatingChatClient(inner)
{
    public override Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default) =>
        base.GetResponseAsync(Hoist(messages), options, cancellationToken);

    public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await foreach (var update in base.GetStreamingResponseAsync(Hoist(messages), options, cancellationToken))
        {
            yield return update;
        }
    }

    internal static List<ChatMessage> Hoist(IEnumerable<ChatMessage> messages)
    {
        var result = new List<ChatMessage>();

        foreach (var message in messages)
        {
            if (message.Role != ChatRole.Tool || !message.Contents.Any(c => c is FunctionResultContent { Result: not null } r && HasMedia(r.Result)))
            {
                result.Add(message);
                continue;
            }

            var media = new List<AIContent>();
            var contents = new List<AIContent>();
            foreach (var content in message.Contents)
            {
                if (content is FunctionResultContent { Result: { } value } call && HasMedia(value))
                {
                    var parts = value is DataContent single ? [single] : ((IEnumerable<AIContent>)value).ToList();
                    var text = string.Join(" ", parts.OfType<TextContent>().Select(t => t.Text));
                    media.AddRange(parts.OfType<DataContent>());
                    contents.Add(new FunctionResultContent(call.CallId, $"{text} La imagen va en el mensaje siguiente.".Trim()));
                }
                else
                {
                    contents.Add(content);
                }
            }

            result.Add(new ChatMessage(message.Role, contents) { AuthorName = message.AuthorName, MessageId = message.MessageId });
            result.Add(new ChatMessage(ChatRole.User, [new TextContent("Imagen devuelta por la herramienta:"), .. media]));
        }

        return result;
    }

    private static bool HasMedia(object value) =>
        value is DataContent || (value is IEnumerable<AIContent> list && list.OfType<DataContent>().Any());
}
