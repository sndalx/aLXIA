namespace aLX.IA.Secrets;

/// <summary>Asks each store in order and returns the first value found.</summary>
public sealed class ChainedSecretResolver(params IReadOnlyList<ISecretResolver> resolvers) : ISecretResolver
{
    public async ValueTask<string?> GetSecretAsync(string name, CancellationToken cancellationToken = default)
    {
        foreach (var resolver in resolvers)
        {
            if (await resolver.GetSecretAsync(name, cancellationToken).ConfigureAwait(false) is { Length: > 0 } value)
            {
                return value;
            }
        }

        return null;
    }
}
