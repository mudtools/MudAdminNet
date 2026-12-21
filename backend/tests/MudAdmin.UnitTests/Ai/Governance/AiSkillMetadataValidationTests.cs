using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Application.System;
using MudAdmin.Domain.AI;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.UnitTests.Testing.TestDoubles;

using MudAdmin.SharedKernel.Domain;
using NSubstitute;

namespace MudAdmin.UnitTests.Ai.Governance;

/// <summary>技能 frontmatter 可选元数据解析与依赖一致性校验口径。</summary>
public sealed class AiSkillMetadataValidationTests
{
    private const string MinimalMd =
        "---\nname: demo\ndescription: 演示技能\n---\n# 标题\n正文";

    [Fact]
    public void 仅名称描述时元数据为空且正文完整()
    {
        var (name, description, metadata, body) = AiSkillZipValidator.ParseSkillMd(MinimalMd);

        Assert.Equal("demo", name);
        Assert.Equal("演示技能", description);
        Assert.True(metadata.IsEmpty);
        Assert.StartsWith("# 标题", body, StringComparison.Ordinal);
    }

    [Fact]
    public void 全量元数据支持行内与块级列表以及整数优先级()
    {
        var content = string.Join('\n',
            "---",
            "name: demo",
            "description: 演示技能",
            "version: 1.2.0",
            "tags: [合同, \"带,逗号\"]",
            "intents:",
            "- 合同审查",
            "- 条款提取",
            "priority: 7",
            "bound_tools:",
            "- business:query_contract",
            "required_permissions: [document:document:upload]",
            "mcp_server_ids: [1]",
            "variables: [user_name, current_date]",
            "---",
            "正文");

        var (_, _, metadata, _) = AiSkillZipValidator.ParseSkillMd(content);

        Assert.Equal("1.2.0", metadata.Version);
        Assert.Equal(["合同", "带,逗号"], metadata.Tags);
        Assert.Equal(["合同审查", "条款提取"], metadata.Intents);
        Assert.Equal(7, metadata.Priority);
        Assert.Equal(["business:query_contract"], metadata.BoundTools);
        Assert.Equal(["document:document:upload"], metadata.RequiredPermissions);
        Assert.Equal(["1"], metadata.McpServerIds);
        Assert.Equal(["user_name", "current_date"], metadata.Variables);
    }

    [Fact]
    public void 未知字段与非整数优先级一律拒绝()
    {
        var unknown = Assert.Throws<ServiceException>(() => AiSkillZipValidator.ParseSkillMd(
            "---\nname: demo\ndescription: d\nunknown_key: v\n---\n正文"));
        Assert.Contains("未知字段：unknown_key", unknown.Message, StringComparison.Ordinal);

        var badPriority = Assert.Throws<ServiceException>(() => AiSkillZipValidator.ParseSkillMd(
            "---\nname: demo\ndescription: d\npriority: high\n---\n正文"));
        Assert.Contains("priority 必须是整数", badPriority.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void 超多项数与非法变量名拒绝()
    {
        var tags = string.Join(", ", Enumerable.Range(0, AiSkillMetadata.MaxTags + 1).Select(i => $"t{i}"));
        var tooMany = Assert.Throws<ServiceException>(() => AiSkillZipValidator.ParseSkillMd(
            $"---\nname: demo\ndescription: d\ntags: [{tags}]\n---\n正文"));
        Assert.Contains($"元数据 Tags 最多 {AiSkillMetadata.MaxTags} 项", tooMany.Message,
            StringComparison.OrdinalIgnoreCase);

        var badVariable = Assert.Throws<ServiceException>(() => AiSkillZipValidator.ParseSkillMd(
            "---\nname: demo\ndescription: d\nvariables: [1bad]\n---\n正文"));
        Assert.Contains("参数化变量名只能包含小写字母", badVariable.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 空元数据不做任何依赖查询()
    {
        var dependencies = new AiSkillDependencyValidatorDouble();

        await dependencies.Validator.ValidateAsync(AiSkillMetadata.Empty, ct: CancellationToken.None);

        await dependencies.ToolCatalog.DidNotReceiveWithAnyArgs().ListAsync(default);
        await dependencies.MenuRepository.DidNotReceiveWithAnyArgs().ListPermissionsAsync(default);
        await dependencies.McpDirectory.DidNotReceiveWithAnyArgs().ListEnabledAsync(default);
    }

    [Fact]
    public async Task 工具键不存在给出可读诊断()
    {
        var dependencies = new AiSkillDependencyValidatorDouble();
        dependencies.ToolCatalog.ListAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<MudAdmin.Application.Ai.Ports.AiToolDescriptor>>
            ([new("a", "a", "a", "test", "business:exists", true)]));
        var metadata = new AiSkillMetadata { BoundTools = ["business:exists", "business:missing"] };

        var exception = await Assert.ThrowsAsync<ServiceException>(
            () => dependencies.Validator.ValidateAsync(metadata, ct: CancellationToken.None));

        Assert.Equal("技能声明的工具不存在：business:missing", exception.Message);
    }

    [Fact]
    public async Task 权限码不存在给出可读诊断()
    {
        var dependencies = new AiSkillDependencyValidatorDouble();
        dependencies.MenuRepository.ListPermissionsAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlySet<string>>(new HashSet<string> { "document:document:upload" }));
        var metadata = new AiSkillMetadata { RequiredPermissions = ["document:missing"] };

        var exception = await Assert.ThrowsAsync<ServiceException>(
            () => dependencies.Validator.ValidateAsync(metadata, ct: CancellationToken.None));

        Assert.Equal("技能声明的权限不存在：document:missing", exception.Message);
    }

    [Theory]
    [InlineData("999")]
    [InlineData("abc")]
    public async Task MCP服务不存在或格式非法时拒绝(string serverId)
    {
        var dependencies = new AiSkillDependencyValidatorDouble();
        dependencies.McpDirectory.ListEnabledAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<MudAdmin.Api.Contracts.Ai.AiMcpServerConnection>>
            ([new(1, "主服务", "http://local", new Dictionary<string, string>(), 1)]));
        var metadata = new AiSkillMetadata { McpServerIds = [serverId] };

        var exception = await Assert.ThrowsAsync<ServiceException>(
            () => dependencies.Validator.ValidateAsync(metadata, ct: CancellationToken.None));

        Assert.Equal($"技能依赖的 MCP 服务不存在或未启用：{serverId}", exception.Message);
    }

    [Fact]
    public async Task 回滚跳过MCP校验但工具与权限仍校验()
    {
        var dependencies = new AiSkillDependencyValidatorDouble();
        dependencies.ToolCatalog.ListAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<MudAdmin.Application.Ai.Ports.AiToolDescriptor>>
            ([new("a", "a", "a", "test", "business:exists", true)]));
        dependencies.MenuRepository.ListPermissionsAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlySet<string>>(new HashSet<string> { "document:ok" }));
        var metadata = new AiSkillMetadata
        {
            BoundTools = ["business:exists"],
            RequiredPermissions = ["document:ok"],
            McpServerIds = ["不存在的MCP"]
        };

        await dependencies.Validator.ValidateAsync(metadata, includeMcpCheck: false, ct: CancellationToken.None);

        await dependencies.McpDirectory.DidNotReceiveWithAnyArgs().ListEnabledAsync(default);
    }

    [Fact]
    public async Task 元数据结构非法时先于依赖查询失败()
    {
        var dependencies = new AiSkillDependencyValidatorDouble();
        var metadata = new AiSkillMetadata { Variables = Enumerable.Range(0, AiSkillMetadata.MaxVariables + 1).Select(i => "v").ToArray() };

        var exception = await Assert.ThrowsAsync<ServiceException>(
            () => dependencies.Validator.ValidateAsync(metadata, ct: CancellationToken.None));

        Assert.Contains($"元数据 Variables 最多 {AiSkillMetadata.MaxVariables} 项", exception.Message,
            StringComparison.OrdinalIgnoreCase);
        await dependencies.ToolCatalog.DidNotReceiveWithAnyArgs().ListAsync(default);
    }

    [Fact]
    public async Task 诊断收集三类缺失且不拒绝()
    {
        var dependencies = new AiSkillDependencyValidatorDouble();
        dependencies.ToolCatalog.ListAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<MudAdmin.Application.Ai.Ports.AiToolDescriptor>>
            ([new("a", "a", "a", "test", "business:exists", true)]));
        dependencies.MenuRepository.ListPermissionsAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlySet<string>>(new HashSet<string> { "document:ok" }));
        dependencies.McpDirectory.ListEnabledAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiMcpServerConnection>>
            ([new(1, "主服务", "http://local", new Dictionary<string, string>(), 1)]));
        var metadata = new AiSkillMetadata
        {
            BoundTools = ["business:exists", "business:missing"],
            RequiredPermissions = ["document:missing"],
            McpServerIds = ["999"]
        };

        var diagnostics = await dependencies.Validator.DiagnoseAsync(metadata, CancellationToken.None);

        Assert.Equal(["business:missing"], diagnostics.MissingTools);
        Assert.Equal(["document:missing"], diagnostics.MissingPermissions);
        Assert.Equal(["999"], diagnostics.UnavailableMcpServers);
    }

    [Fact]
    public async Task 诊断对空元数据不发起任何查询()
    {
        var dependencies = new AiSkillDependencyValidatorDouble();

        var diagnostics = await dependencies.Validator.DiagnoseAsync(AiSkillMetadata.Empty, CancellationToken.None);

        Assert.Empty(diagnostics.MissingTools);
        Assert.Empty(diagnostics.MissingPermissions);
        Assert.Empty(diagnostics.UnavailableMcpServers);
        await dependencies.ToolCatalog.DidNotReceiveWithAnyArgs().ListAsync(default);
    }

    [Fact]
    public async Task 依赖全部可用时诊断为空且不误报()
    {
        var dependencies = new AiSkillDependencyValidatorDouble();
        dependencies.ToolCatalog.ListAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<MudAdmin.Application.Ai.Ports.AiToolDescriptor>>
            ([new("a", "a", "a", "test", "business:exists", true)]));
        dependencies.MenuRepository.ListPermissionsAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlySet<string>>(new HashSet<string> { "document:ok" }));
        dependencies.McpDirectory.ListEnabledAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiMcpServerConnection>>
            ([new(1, "主服务", "http://local", new Dictionary<string, string>(), 1)]));
        var metadata = new AiSkillMetadata
        {
            BoundTools = ["business:exists"],
            RequiredPermissions = ["document:ok"],
            McpServerIds = ["1"]
        };

        var diagnostics = await dependencies.Validator.DiagnoseAsync(metadata, CancellationToken.None);

        Assert.Empty(diagnostics.MissingTools);
        Assert.Empty(diagnostics.MissingPermissions);
        Assert.Empty(diagnostics.UnavailableMcpServers);
    }
}
