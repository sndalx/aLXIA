using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using aLX.IA.Audit;
using aLX.IA.Policy;
using Microsoft.Extensions.AI;

namespace aLX.IA.Tests;

public class ToolPipelineTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static AIFunctionArguments Args(params (string Key, object? Value)[] values) =>
        new(values.ToDictionary(v => v.Key, v => v.Value));

    private static JsonElement Json(object? result) => Assert.IsType<JsonElement>(result);

    private static string ErrorCode(object? result) =>
        Json(result).GetProperty("error").GetProperty("code").GetString()!;

    [Fact]
    public async Task A_read_tool_runs_and_leaves_a_complete_audit_record()
    {
        var (functions, _, audit) = TestCatalog.Create();

        var result = await functions["fake_echo"].InvokeAsync(Args(("target", "srv-pruebas"), ("text", "hola")), Ct);

        Assert.Equal("srv-pruebas: hola", Json(result).GetString());

        var record = Assert.Single(audit.Records);
        Assert.Equal(AuditOutcome.Ok, record.Outcome);
        Assert.Equal(PolicyOutcome.Allow, record.Decision);
        Assert.Equal("fake_echo", record.Tool);
        Assert.Equal(ToolEffect.Read, record.Effect);
        Assert.Equal("srv-pruebas", record.Target);
        Assert.Equal("hola", record.Arguments.GetProperty("text").GetString());
        Assert.Equal(TestCatalog.Context.User, record.User);
        Assert.Equal(TestCatalog.Context.Provider, record.Provider);
        Assert.Equal(TestCatalog.Context.Model, record.Model);
        Assert.Equal(TestCatalog.Context.ConversationId, record.ConversationId);

        var expected = Encoding.UTF8.GetBytes("\"srv-pruebas: hola\"");
        Assert.NotNull(record.Result);
        Assert.Equal(expected.Length, record.Result.Bytes);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(expected)), record.Result.Sha256);
        Assert.False(record.Result.Truncated);
    }

    [Fact]
    public async Task The_audit_summary_carries_the_limits_of_a_bounded_result()
    {
        var (functions, _, audit) = TestCatalog.Create();

        var result = await functions["fake_rows"].InvokeAsync(Args(("count", 3)), Ct);

        Assert.Equal(3, Json(result).GetProperty("items").GetArrayLength());
        Assert.True(Json(result).GetProperty("truncated").GetBoolean());

        var summary = Assert.Single(audit.Records).Result;
        Assert.NotNull(summary);
        Assert.Equal(3, summary.ItemCount);
        Assert.True(summary.Truncated);
    }

    [Fact]
    public async Task A_write_tool_is_not_executed_and_the_model_gets_a_structured_denial()
    {
        var (functions, skill, audit) = TestCatalog.Create();

        var result = await functions["fake_write"].InvokeAsync(Args(("text", "x")), Ct);

        Assert.Equal(ToolError.ApprovalRequired, ErrorCode(result));
        Assert.Equal(0, skill.WriteCalls);

        var record = Assert.Single(audit.Records);
        Assert.Equal(AuditOutcome.Denied, record.Outcome);
        Assert.Equal(PolicyOutcome.RequiresApproval, record.Decision);
        Assert.Equal("x", record.Arguments.GetProperty("text").GetString());
        Assert.Null(record.Result);
    }

    [Fact]
    public async Task A_custom_policy_can_deny_by_target()
    {
        var (functions, _, audit) = TestCatalog.Create(builder => builder.Policy = new DenyTarget("prod"));

        var result = await functions["fake_echo"].InvokeAsync(Args(("target", "prod"), ("text", "hola")), Ct);

        Assert.Equal(ToolError.Denied, ErrorCode(result));
        Assert.Equal("target not allowed", Json(result).GetProperty("error").GetProperty("message").GetString());
        Assert.Equal(AuditOutcome.Denied, Assert.Single(audit.Records).Outcome);
    }

    [Fact]
    public async Task A_foreseen_failure_goes_back_to_the_model_as_an_error()
    {
        var (functions, _, audit) = TestCatalog.Create();

        var result = await functions["fake_unknown_target"].InvokeAsync(Args(), Ct);

        Assert.Equal("unknown_target", ErrorCode(result));

        var record = Assert.Single(audit.Records);
        Assert.Equal(AuditOutcome.Error, record.Outcome);
        Assert.Equal("unknown_target", record.ErrorCode);
    }

    [Fact]
    public async Task An_unforeseen_exception_is_audited_and_rethrown()
    {
        var (functions, _, audit) = TestCatalog.Create();

        await Assert.ThrowsAsync<InvalidOperationException>(
            async () => await functions["fake_crash"].InvokeAsync(Args(), Ct));

        var record = Assert.Single(audit.Records);
        Assert.Equal(AuditOutcome.Failed, record.Outcome);
        Assert.Equal(nameof(InvalidOperationException), record.ErrorCode);
    }

    [Fact]
    public async Task A_result_over_the_limit_is_replaced_by_an_error()
    {
        var (functions, _, audit) = TestCatalog.Create();

        var result = await functions["fake_big"].InvokeAsync(Args(), Ct);

        Assert.Equal(ToolError.ResultTooLarge, ErrorCode(result));
        Assert.Equal(ToolError.ResultTooLarge, Assert.Single(audit.Records).ErrorCode);
    }

    [Fact]
    public async Task Media_passes_through_as_content_with_its_own_limit()
    {
        var (functions, _, audit) = TestCatalog.Create();

        // 2.000 bytes of image are over MaxResultBytes (1.000) but are media, not JSON.
        var result = await functions["fake_image"].InvokeAsync(Args(), Ct);
        var contents = Assert.IsAssignableFrom<IEnumerable<AIContent>>(result);
        Assert.Equal(2_000, Assert.Single(contents.OfType<DataContent>()).Data.Length);
        Assert.Equal(2_000, Assert.Single(audit.Records).Result!.Bytes);

        var (limited, _, limitedAudit) = TestCatalog.Create(builder => builder.Options.MaxMediaBytes = 1_000);
        Assert.Equal(ToolError.ResultTooLarge, ErrorCode(await limited["fake_image"].InvokeAsync(Args(), Ct)));
        Assert.Equal(AuditOutcome.Error, Assert.Single(limitedAudit.Records).Outcome);
    }

    [Fact]
    public async Task Without_audit_there_is_no_result()
    {
        var (functions, _, audit) = TestCatalog.Create();
        audit.Fail = true;

        await Assert.ThrowsAsync<IOException>(
            async () => await functions["fake_echo"].InvokeAsync(Args(("target", "a"), ("text", "b")), Ct));
    }

    [Fact]
    public async Task A_policy_that_fails_means_nothing_runs()
    {
        var (functions, skill, audit) = TestCatalog.Create(builder => builder.Policy = new BrokenPolicy());

        await Assert.ThrowsAsync<NotSupportedException>(
            async () => await functions["fake_write"].InvokeAsync(Args(("text", "x")), Ct));

        Assert.Equal(0, skill.WriteCalls);
        var record = Assert.Single(audit.Records);
        Assert.Equal(AuditOutcome.Failed, record.Outcome);
        Assert.Null(record.Decision);
    }

    [Fact]
    public void A_governed_function_does_not_expose_what_it_wraps()
    {
        var (functions, _, _) = TestCatalog.Create();
        var function = functions["fake_write"];

        Assert.Null(function.UnderlyingMethod);
        Assert.Null(function.GetService(typeof(FakeSkill)));
        Assert.Equal("fake", function.Descriptor.Skill);
        Assert.Equal(ToolEffect.Write, function.Descriptor.Effect);
        Assert.Equal("Escribe algo.", function.Description);
        Assert.True(function.JsonSchema.GetProperty("properties").TryGetProperty("text", out _));
    }

    private sealed class DenyTarget(string target) : IToolPolicy
    {
        public ValueTask<PolicyDecision> EvaluateAsync(ToolRequest request, CancellationToken cancellationToken) =>
            new(request.Target == target ? PolicyDecision.Deny("target not allowed") : PolicyDecision.Allow);
    }

    private sealed class BrokenPolicy : IToolPolicy
    {
        public ValueTask<PolicyDecision> EvaluateAsync(ToolRequest request, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
