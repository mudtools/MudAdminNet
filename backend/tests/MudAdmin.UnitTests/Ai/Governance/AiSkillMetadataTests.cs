using MudAdmin.Domain.AI;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.UnitTests.Ai.Governance;

/// <summary>
/// 技能结构化元数据的解析与结构校验：旧包空值兼容、序列化往返、各字段上限与变量名规则。
/// 存在性校验（工具键 / 权限码 / MCP 服务）不在此层，见应用层用例。
/// </summary>
public sealed class AiSkillMetadataTests
{
    [Fact]
    public void 空值与损坏JSON一律回落空元数据()
    {
        Assert.True(AiSkillMetadata.Deserialize(null).IsEmpty);
        Assert.True(AiSkillMetadata.Deserialize("   ").IsEmpty);
        Assert.True(AiSkillMetadata.Deserialize("{bad json").IsEmpty);

        var empty = AiSkillMetadata.Deserialize(null);
        Assert.Null(empty.Serialize());
        Assert.Equal(AiSkillMetadata.Empty, empty);
    }

    [Fact]
    public void 元数据序列化可往返且空元数据不落库()
    {
        var metadata = new AiSkillMetadata
        {
            Version = "1.2.0",
            Tags = ["报表", "导出"],
            Intents = ["生成月报"],
            Priority = 3,
            BoundTools = ["business:dept-tree"],
            RequiredPermissions = ["system:user:list"],
            McpServerIds = ["demo-mcp"],
            Variables = ["dept_name", "current_date"]
        };

        var json = metadata.Serialize();
        Assert.NotNull(json);

        var restored = AiSkillMetadata.Deserialize(json);
        Assert.Equal(metadata.Version, restored.Version);
        Assert.Equal(metadata.Tags, restored.Tags);
        Assert.Equal(metadata.Intents, restored.Intents);
        Assert.Equal(metadata.Priority, restored.Priority);
        Assert.Equal(metadata.BoundTools, restored.BoundTools);
        Assert.Equal(metadata.RequiredPermissions, restored.RequiredPermissions);
        Assert.Equal(metadata.McpServerIds, restored.McpServerIds);
        Assert.Equal(metadata.Variables, restored.Variables);
        Assert.False(restored.IsEmpty);
        Assert.Empty(restored.Validate());
    }

    [Fact]
    public void 超上限字段逐项给出中文诊断()
    {
        var metadata = new AiSkillMetadata
        {
            Version = new string('v', AiSkillMetadata.MaxVersionChars + 1),
            Tags = Enumerable.Repeat("标签", AiSkillMetadata.MaxTags + 1).ToArray(),
            BoundTools = [new string('t', AiSkillMetadata.MaxToolKeyChars + 1)],
            RequiredPermissions = [string.Empty],
            McpServerIds = [new string('m', AiSkillMetadata.MaxItemChars + 1)]
        };

        var issues = metadata.Validate();

        Assert.Contains(issues, issue => issue.Contains("version"));
        Assert.Contains(issues, issue => issue.Contains(nameof(AiSkillMetadata.Tags)));
        Assert.Contains(issues, issue => issue.Contains(nameof(AiSkillMetadata.BoundTools)));
        Assert.Contains(issues, issue => issue.Contains(nameof(AiSkillMetadata.RequiredPermissions)));
        Assert.Contains(issues, issue => issue.Contains(nameof(AiSkillMetadata.McpServerIds)));
    }

    [Fact]
    public void 参数化变量数量与命名规则受校验()
    {
        var tooMany = new AiSkillMetadata
        {
            Variables = Enumerable.Range(0, AiSkillMetadata.MaxVariables + 1)
                .Select(index => $"var_{index}").ToArray()
        };
        Assert.Contains(tooMany.Validate(), issue => issue.Contains("variables"));

        var illegal = new AiSkillMetadata { Variables = ["Upper", "1abc", "has-dash", "ok_name", ""] };
        var issues = illegal.Validate();

        Assert.Equal(4, issues.Count);
        Assert.Contains(issues, issue => issue.Contains("大写") || issue.Contains("字母开头"));
        Assert.Contains(issues, issue => issue.Contains("下划线"));

        var legal = new AiSkillMetadata { Variables = ["a", "a1_b", "x"] };
        Assert.Empty(legal.Validate());
    }

    [Fact]
    public void 校验失败抛出领域异常且保留全部诊断()
    {
        var metadata = new AiSkillMetadata
        {
            Tags = Enumerable.Repeat("t", AiSkillMetadata.MaxTags + 1).ToArray(),
            Variables = ["BAD-NAME"]
        };

        var exception = Assert.Throws<DomainException>(() => metadata.EnsureValid());
        Assert.Contains(nameof(AiSkillMetadata.Tags), exception.Message);
        Assert.Contains("参数化变量名", exception.Message);
    }
}
