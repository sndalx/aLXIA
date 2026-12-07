using System.Net;
using System.Text;
using System.Text.Json;

namespace aLX.IA.Http.Tests;

public sealed class HttpSkillTests : IDisposable
{
    private const string Token = "Bearer SECRETO-NO-SALE";

    private readonly FakeHandler _handler = new();
    private readonly HttpSkillOptions _options = new();
    private readonly HttpSkill _skill;

    public HttpSkillTests()
    {
        var api = new HttpTarget { BaseAddress = new Uri("https://api.test/v1"), Description = "API de la GMAO" };
        api.Headers["Authorization"] = Token;
        _options.Targets["gmao"] = api;
        _skill = new HttpSkill(_options, _handler);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _skill.Dispose();
        _handler.Dispose();
    }

    [Fact]
    public async Task A_get_goes_under_the_base_address_with_the_target_headers_and_returns_the_body()
    {
        _handler.Respond = request => Text(HttpStatusCode.OK, """{"id":12,"nombre":"BOMBA-12"}""", "application/json");

        var result = await _skill.GetAsync("gmao", "equipos/12?incluir=ordenes", Ct);

        var request = Assert.Single(_handler.Requests);
        Assert.Equal("https://api.test/v1/equipos/12?incluir=ordenes", request.RequestUri!.ToString());
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal(Token, request.Headers.Authorization!.ToString());

        Assert.Equal(200, result.Status);
        Assert.Equal("equipos/12?incluir=ordenes", result.Path);
        Assert.Equal("""{"id":12,"nombre":"BOMBA-12"}""", result.Body);
        Assert.False(result.Truncated);
        Assert.DoesNotContain("SECRETO", JsonSerializer.Serialize(result), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("../admin")]
    [InlineData("equipos/../../admin")]
    [InlineData("%2e%2e/admin")]
    [InlineData("https://otro.test/robar?d=1")]
    [InlineData("equipos\\12")]
    public async Task A_path_cannot_leave_the_api(string path)
    {
        var exception = await Assert.ThrowsAsync<ToolException>(() => _skill.GetAsync("gmao", path, Ct));

        Assert.Equal("invalid_path", exception.Code);
        Assert.Empty(_handler.Requests);
    }

    [Fact]
    public async Task Leading_slashes_stay_inside_the_api()
    {
        await _skill.GetAsync("gmao", "//otro.test/robar", Ct);

        Assert.Equal("https://api.test/v1/otro.test/robar", Assert.Single(_handler.Requests).RequestUri!.ToString());
    }

    [Fact]
    public async Task Redirects_are_followed_only_inside_the_api()
    {
        _handler.Respond = request => request.RequestUri!.AbsolutePath switch
        {
            "/v1/viejo" => Redirect("/v1/nuevo"),
            "/v1/nuevo" => Text(HttpStatusCode.OK, "aquí estoy", "text/plain"),
            _ => Redirect("https://otro.test/fuera"),
        };

        var inside = await _skill.GetAsync("gmao", "viejo", Ct);
        Assert.Equal("aquí estoy", inside.Body);
        Assert.Equal("nuevo", inside.Path);

        var outside = await Assert.ThrowsAsync<ToolException>(() => _skill.GetAsync("gmao", "escapa", Ct));
        Assert.Equal("redirect_outside", outside.Code);
        Assert.DoesNotContain("otro.test", outside.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_error_status_is_a_result_with_its_body()
    {
        _handler.Respond = _ => Text(HttpStatusCode.NotFound, """{"error":"equipo no encontrado"}""", "application/problem+json");

        var result = await _skill.GetAsync("gmao", "equipos/999", Ct);

        Assert.Equal(404, result.Status);
        Assert.Contains("no encontrado", result.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_binary_body_is_not_returned_and_a_long_one_is_cut()
    {
        _handler.Respond = _ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent([0x89, 0x50, 0x4E, 0x47, 0, 0, 0]) { Headers = { ContentType = new("image/png") } },
        };
        var binary = await _skill.GetAsync("gmao", "foto", Ct);
        Assert.Null(binary.Body);
        Assert.Contains("image/png", binary.Note, StringComparison.Ordinal);

        _options.MaxTextBytes = 10;
        _handler.Respond = _ => Text(HttpStatusCode.OK, "ñññññññññññññññ", "text/plain");
        var cut = await _skill.GetAsync("gmao", "largo", Ct);
        Assert.Equal("ñññññ", cut.Body);
        Assert.True(cut.Truncated);
    }

    [Fact]
    public async Task Timeouts_and_network_errors_do_not_reveal_the_host()
    {
        _options.Timeout = TimeSpan.FromMilliseconds(100);
        _handler.Delay = TimeSpan.FromSeconds(5);
        var timeout = await Assert.ThrowsAsync<ToolException>(() => _skill.GetAsync("gmao", "lento", Ct));
        Assert.Equal("timeout", timeout.Code);

        _handler.Delay = TimeSpan.Zero;
        _handler.Respond = _ => throw new HttpRequestException("No such host is known. (api.test:443)");
        var failed = await Assert.ThrowsAsync<ToolException>(() => _skill.GetAsync("gmao", "x", Ct));
        Assert.Equal("request_failed", failed.Code);
        Assert.DoesNotContain("api.test", failed.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Targets_are_listed_without_their_address_and_must_be_http()
    {
        Assert.Equal(new HttpTargetInfo("gmao", "API de la GMAO"), Assert.Single(_skill.ListTargets().Targets));

        var options = new HttpSkillOptions();
        options.Targets["ftp"] = new HttpTarget { BaseAddress = new Uri("ftp://ficheros.test/") };
        Assert.Throws<ArgumentException>(() => new HttpSkill(options));
    }

    [Fact]
    public async Task A_header_secret_is_asked_on_every_call_and_a_missing_one_stops_the_call()
    {
        var secrets = new Secrets();
        var options = new HttpSkillOptions { Secrets = secrets };
        var api = new HttpTarget { BaseAddress = new Uri("https://api.test/v1/") };
        api.HeaderSecrets["Authorization"] = "gmao/token";
        options.Targets["gmao"] = api;
        using var skill = new HttpSkill(options, _handler);

        secrets.Value = "Bearer PRIMERO";
        await skill.GetAsync("gmao", "equipos", Ct);
        secrets.Value = "Bearer ROTADO";
        await skill.GetAsync("gmao", "equipos", Ct);

        Assert.Equal(["Bearer PRIMERO", "Bearer ROTADO"], _handler.Requests.Select(r => r.Headers.Authorization!.ToString()));

        secrets.Value = null;
        var exception = await Assert.ThrowsAsync<ToolException>(() => skill.GetAsync("gmao", "equipos", Ct));
        Assert.Equal("secret_missing", exception.Code);
        Assert.Equal(2, _handler.Requests.Count);
    }

    private sealed class Secrets : aLX.IA.Secrets.ISecretResolver
    {
        public string? Value { get; set; }

        public ValueTask<string?> GetSecretAsync(string name, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(name == "gmao/token" ? Value : null);
    }

    private static HttpResponseMessage Text(HttpStatusCode status, string body, string mediaType) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, mediaType) };

    private static HttpResponseMessage Redirect(string location) =>
        new(HttpStatusCode.Found) { Headers = { Location = new Uri(location, UriKind.RelativeOrAbsolute) } };

    private sealed class FakeHandler : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        public Func<HttpRequestMessage, HttpResponseMessage> Respond { get; set; } = _ => new HttpResponseMessage(HttpStatusCode.OK);

        public TimeSpan Delay { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            if (Delay > TimeSpan.Zero)
            {
                await Task.Delay(Delay, cancellationToken).ConfigureAwait(false);
            }

            return Respond(request);
        }
    }
}
