using System.ComponentModel;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using aLX.IA.Secrets;

namespace aLX.IA.Http;

public sealed record HttpTargetInfo(string Target, string? Description);

public sealed record HttpTargetList(IReadOnlyList<HttpTargetInfo> Targets) : IBoundedResult
{
    public bool Truncated => false;

    public int? ItemCount => Targets.Count;
}

/// <param name="Path">The path that was finally read, relative to the target, after redirects.</param>
/// <param name="Status">HTTP status code. An error status is a result too: its body often says why.</param>
/// <param name="Headers">A few useful response headers; never cookies.</param>
/// <param name="Body">The body as text, or null when it is not text (see <paramref name="Note"/>).</param>
/// <param name="Bytes">Bytes of body read.</param>
/// <param name="Truncated">True when the body was longer than what is returned.</param>
public sealed record HttpResult(
    string Target,
    string Path,
    int Status,
    string? ContentType,
    IReadOnlyDictionary<string, string> Headers,
    string? Body,
    long Bytes,
    bool Truncated,
    string? Note) : IBoundedResult
{
    public int? ItemCount => null;
}

/// <summary>
/// Read-only access to HTTP APIs: only <c>GET</c>, only under the base address of a target, with
/// redirects followed only while they stay there, and with a size limit (ADR-0003).
/// </summary>
public sealed class HttpSkill : IDisposable
{
    private static readonly string[] ReturnedHeaders = ["Content-Type", "Content-Length", "Content-Language", "Last-Modified", "ETag", "Location", "Retry-After"];

    private readonly HttpSkillOptions _options;
    private readonly HttpClient _client;

    /// <param name="handler">For tests or a host's own handler. It must not follow redirects by itself.</param>
    public HttpSkill(HttpSkillOptions options, HttpMessageHandler? handler = null)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (options.Targets.Count == 0)
        {
            throw new ArgumentException("At least one HTTP target is required.", nameof(options));
        }

        foreach (var (alias, target) in options.Targets)
        {
            if (!target.BaseAddress.IsAbsoluteUri || target.BaseAddress.Scheme is not ("https" or "http"))
            {
                throw new ArgumentException($"The base address of HTTP target '{alias}' must be an absolute http or https address.", nameof(options));
            }
        }

        _options = options;
        _client = new HttpClient(
            handler ?? new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false, ConnectTimeout = TimeSpan.FromSeconds(10) },
            disposeHandler: handler is null)
        {
            Timeout = Timeout.InfiniteTimeSpan,
        };
    }

    [Tool("http_list_targets", ToolEffect.Read)]
    [Description("Lista las API HTTP disponibles (alias y descripción). Úsala primero si no conoces el alias.")]
    public HttpTargetList ListTargets() =>
        new([.. _options.Targets
            .OrderBy(target => target.Key, StringComparer.OrdinalIgnoreCase)
            .Select(target => new HttpTargetInfo(target.Key, target.Value.Description))]);

    [Tool("http_get", ToolEffect.Read)]
    [Description("Hace un GET a una API HTTP permitida y devuelve el código de estado, el tipo de contenido y el cuerpo como texto. La ruta es relativa a la API del destino y puede llevar parámetros (?clave=valor). Un estado de error (404, 500) también es una respuesta: lee su cuerpo.")]
    public async Task<HttpResult> GetAsync(
        [Description("Alias de la API.")] string target,
        [Description("Ruta relativa a la API, por ejemplo 'equipos/12?incluir=ordenes'. Vacío para la raíz.")] string path = "",
        CancellationToken cancellationToken = default)
    {
        var (alias, api) = GetTarget(target);
        var baseAddress = WithTrailingSlash(api.BaseAddress);
        var address = Resolve(baseAddress, path ?? "");

        var headers = new List<KeyValuePair<string, string>>(api.Headers);
        foreach (var (name, secret) in api.HeaderSecrets)
        {
            headers.Add(new(name, await _options.Secrets.GetRequiredSecretAsync(secret, alias, cancellationToken).ConfigureAwait(false)));
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_options.Timeout);

        try
        {
            for (var redirects = 0; ; redirects++)
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, address);
                foreach (var (name, value) in headers)
                {
                    request.Headers.TryAddWithoutValidation(name, value);
                }

                using var response = await _client
                    .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
                    .ConfigureAwait(false);

                if (IsRedirect(response.StatusCode) && response.Headers.Location is { } location)
                {
                    var next = location.IsAbsoluteUri ? location : new Uri(address, location);
                    if (!IsUnder(baseAddress, next))
                    {
                        throw new ToolException(
                            "redirect_outside",
                            $"The API answered {(int)response.StatusCode} with a redirect outside target '{alias}', which is not followed.");
                    }

                    if (redirects == _options.MaxRedirects)
                    {
                        throw new ToolException("too_many_redirects", $"More than {_options.MaxRedirects} redirects.");
                    }

                    address = next;
                    continue;
                }

                return await ReadAsync(alias, baseAddress, address, response, timeout.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new ToolException("timeout", $"The API of target '{alias}' did not answer within {_options.Timeout.TotalSeconds:0} s.");
        }
        catch (HttpRequestException)
        {
            // The exception names the host; the model only knows the alias.
            throw new ToolException("request_failed", $"Could not reach the API of target '{alias}'.");
        }
    }

    public void Dispose() => _client.Dispose();

    private async Task<HttpResult> ReadAsync(
        string alias,
        Uri baseAddress,
        Uri address,
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        var contentType = response.Content.Headers.ContentType;
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in ReturnedHeaders)
        {
            if (response.Headers.TryGetValues(name, out var values) || response.Content.Headers.TryGetValues(name, out values))
            {
                headers[name] = string.Join(", ", values);
            }
        }

        // Read at most one byte more than the limit, to know whether there was more.
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        var buffer = new byte[_options.MaxResponseBytes + 1];
        var read = await stream.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, cancellationToken).ConfigureAwait(false);
        var cut = read > _options.MaxResponseBytes;
        var bytes = Math.Min(read, _options.MaxResponseBytes);

        var relative = Uri.UnescapeDataString(baseAddress.MakeRelativeUri(address).OriginalString);
        if (!IsText(contentType, buffer.AsSpan(0, bytes)))
        {
            return new HttpResult(
                alias,
                relative,
                (int)response.StatusCode,
                contentType?.ToString(),
                headers,
                Body: null,
                bytes,
                cut,
                $"The body is not text ({contentType?.MediaType ?? "no content type"}), so it is not returned.");
        }

        var encoding = GetEncoding(contentType);
        var text = encoding.GetString(buffer, 0, bytes);
        var truncated = cut;
        if (Encoding.UTF8.GetByteCount(text) > _options.MaxTextBytes)
        {
            text = CutToBytes(text, _options.MaxTextBytes);
            truncated = true;
        }

        return new HttpResult(alias, relative, (int)response.StatusCode, contentType?.ToString(), headers, text, bytes, truncated, Note: null);
    }

    /// <summary>
    /// Joins the path to the base address and checks the result stays under it. The model gives a
    /// relative path: never a host, a scheme or a way out with <c>..</c>.
    /// </summary>
    private static Uri Resolve(Uri baseAddress, string path)
    {
        var trimmed = path.Trim().TrimStart('/');
        var decoded = Uri.UnescapeDataString(trimmed);
        if (decoded.Contains("://", StringComparison.Ordinal)
            || decoded.StartsWith("//", StringComparison.Ordinal)
            || decoded.Contains('\\', StringComparison.Ordinal)
            || decoded.Split('/', '?', '#').Any(segment => segment is ".." or ".")
            || decoded.Any(char.IsControl))
        {
            throw new ToolException("invalid_path", $"'{path}' must be a path relative to the API, without '..', a host or a scheme.");
        }

        var hash = trimmed.IndexOf('#', StringComparison.Ordinal);
        var address = new Uri(baseAddress, hash >= 0 ? trimmed[..hash] : trimmed);
        return IsUnder(baseAddress, address)
            ? address
            : throw new ToolException("invalid_path", $"'{path}' leaves the API of the target.");
    }

    private static bool IsUnder(Uri baseAddress, Uri address) =>
        address.IsAbsoluteUri
        && string.Equals(address.Scheme, baseAddress.Scheme, StringComparison.OrdinalIgnoreCase)
        && string.Equals(address.IdnHost, baseAddress.IdnHost, StringComparison.OrdinalIgnoreCase)
        && address.Port == baseAddress.Port
        && string.IsNullOrEmpty(address.UserInfo)
        && address.AbsolutePath.StartsWith(baseAddress.AbsolutePath, StringComparison.Ordinal);

    private static Uri WithTrailingSlash(Uri address) =>
        address.AbsolutePath.EndsWith('/') ? address : new Uri(address.GetLeftPart(UriPartial.Path) + "/");

    private static bool IsRedirect(HttpStatusCode status) =>
        status is HttpStatusCode.MovedPermanently or HttpStatusCode.Found or HttpStatusCode.SeeOther
            or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect;

    private static bool IsText(MediaTypeHeaderValue? contentType, ReadOnlySpan<byte> body)
    {
        var mediaType = contentType?.MediaType?.ToLowerInvariant();
        if (mediaType is null)
        {
            // Without a content type, text is what has no NUL bytes.
            return !body.Contains((byte)0);
        }

        return mediaType.StartsWith("text/", StringComparison.Ordinal)
            || mediaType.EndsWith("+json", StringComparison.Ordinal)
            || mediaType.EndsWith("+xml", StringComparison.Ordinal)
            || mediaType is "application/json" or "application/xml" or "application/javascript"
                or "application/x-www-form-urlencoded" or "application/yaml" or "application/x-yaml"
                or "application/x-ndjson" or "application/csv" or "application/graphql-response+json";
    }

    private static Encoding GetEncoding(MediaTypeHeaderValue? contentType)
    {
        try
        {
            return contentType?.CharSet is { Length: > 0 } charset
                ? Encoding.GetEncoding(charset.Trim('"'))
                : Encoding.UTF8;
        }
        catch (ArgumentException)
        {
            return Encoding.UTF8;
        }
    }

    private static string CutToBytes(string text, int maxBytes)
    {
        var length = Math.Min(text.Length, maxBytes);
        while (length > 0 && Encoding.UTF8.GetByteCount(text.AsSpan(0, length)) > maxBytes)
        {
            length -= Math.Max(1, length / 16);
        }

        if (length > 0 && char.IsHighSurrogate(text[length - 1]))
        {
            length--;
        }

        return text[..length];
    }

    private (string Alias, HttpTarget Target) GetTarget(string target) =>
        target is not null && _options.Targets.TryGetValue(target.Trim(), out var api)
            ? (target.Trim(), api)
            : throw new ToolException(
                "unknown_target",
                $"There is no HTTP target '{target}'. Available: {string.Join(", ", _options.Targets.Keys.Order(StringComparer.OrdinalIgnoreCase))}.");
}
