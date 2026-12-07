using System.Text;
using aLX.IA.Secrets;
using Microsoft.Extensions.Configuration;

namespace aLX.IA.Tests;

public sealed class SecretResolverTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("vps-prod/password", "", "VPS_PROD_PASSWORD")]
    [InlineData("ALXIA_VPS_PASSWORD", "", "ALXIA_VPS_PASSWORD")]
    [InlineData("gmao/token", "ALXIA_SECRET_", "ALXIA_SECRET_GMAO_TOKEN")]
    public void A_secret_name_becomes_an_environment_variable_name(string name, string prefix, string variable) =>
        Assert.Equal(variable, new EnvironmentSecretResolver(prefix).VariableName(name));

    [Fact]
    public async Task Environment_variables_are_the_default_store()
    {
        var variable = "ALXIA_TEST_SECRET_" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        Environment.SetEnvironmentVariable(variable, "valor");
        try
        {
            Assert.Equal("valor", await EnvironmentSecretResolver.Default.GetSecretAsync(variable.ToLowerInvariant(), Ct));
            Assert.Null(await EnvironmentSecretResolver.Default.GetSecretAsync(variable + "_NO", Ct));
        }
        finally
        {
            Environment.SetEnvironmentVariable(variable, null);
        }
    }

    [Fact]
    public async Task A_configuration_store_reads_names_as_sections_and_a_chain_takes_the_first_value()
    {
        using var json = new MemoryStream(Encoding.UTF8.GetBytes("""{ "vps-prod": { "password": "del-fichero" } }"""));
        var file = new ConfigurationSecretResolver(new ConfigurationBuilder().AddJsonStream(json).Build());
        var chain = new ChainedSecretResolver(file, new FixedResolver("gmao/token", "del-segundo"));

        Assert.Equal("del-fichero", await file.GetSecretAsync("vps-prod/password", Ct));
        Assert.Equal("del-fichero", await chain.GetSecretAsync("vps-prod/password", Ct));
        Assert.Equal("del-segundo", await chain.GetSecretAsync("gmao/token", Ct));
        Assert.Null(await chain.GetSecretAsync("otro/secreto", Ct));
    }

    [Fact]
    public async Task A_missing_secret_names_the_target_but_not_the_secret()
    {
        var exception = await Assert.ThrowsAsync<ToolException>(
            () => new FixedResolver("a", "b").GetRequiredSecretAsync("vps-prod/password", "vps", Ct).AsTask());

        Assert.Equal("secret_missing", exception.Code);
        Assert.Contains("vps", exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("password", exception.Message, StringComparison.Ordinal);
    }

    private sealed class FixedResolver(string name, string value) : ISecretResolver
    {
        public ValueTask<string?> GetSecretAsync(string secret, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(secret == name ? value : null);
    }
}
