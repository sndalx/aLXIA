using System.ComponentModel;

namespace aLX.IA.Tests;

public class ToolCatalogBuilderTests
{
    [Fact]
    public void A_catalog_cannot_be_built_without_an_audit_sink()
    {
        var builder = new ToolCatalogBuilder().AddSkill(new FakeSkill());

        Assert.Throws<InvalidOperationException>(() => builder.Build());
    }

    [Fact]
    public void The_catalog_lists_every_tool_with_its_effect()
    {
        var catalog = new ToolCatalogBuilder { AuditSink = new MemoryAuditSink() }.AddSkill(new FakeSkill()).Build();

        Assert.Equal(7, catalog.Tools.Count);
        Assert.Equal(ToolEffect.Write, catalog.Tools.Single(t => t.Name == "fake_write").Effect);
        Assert.All(catalog.Tools, tool => Assert.Equal("fake", tool.Skill));
    }

    [Fact]
    public void A_skill_cannot_be_registered_twice()
    {
        var builder = new ToolCatalogBuilder().AddSkill(new FakeSkill());

        Assert.Throws<ArgumentException>(() => builder.AddSkill(new FakeSkill()));
    }

    [Fact]
    public void A_tool_name_must_be_snake_case_with_a_skill_prefix()
    {
        Assert.Throws<ArgumentException>(() => new ToolCatalogBuilder().AddSkill(new BadName()));
    }

    [Fact]
    public void A_tool_needs_a_description()
    {
        Assert.Throws<ArgumentException>(() => new ToolCatalogBuilder().AddSkill(new NoDescription()));
    }

    [Fact]
    public void A_class_without_tools_is_not_a_skill()
    {
        Assert.Throws<ArgumentException>(() => new ToolCatalogBuilder().AddSkill(new object()));
    }

    private sealed class BadName
    {
        [Tool("Query", ToolEffect.Read)]
        [Description("x")]
        public string Query() => "";
    }

    private sealed class NoDescription
    {
        [Tool("bad_query", ToolEffect.Read)]
        public string Query() => "";
    }
}
