using System.Globalization;
using System.Text.Json;

using FreeSql;

using Microsoft.Extensions.Time.Testing;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Application.System;
using MudAdmin.Application.System.AiAsset;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Persistence.FreeSql.Persistence.EntityMappings;
using MudAdmin.Persistence.FreeSql.Persistence.Repositories;
using MudAdmin.Persistence.FreeSql.ReadModels.System;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;

using NSubstitute;

using MudAdmin.UnitTests.Testing.TestDoubles;
namespace MudAdmin.UnitTests.Ai.Agent;

public sealed class AiAgentConfigComparerTests
{
    [Fact]
    public void 对象属性顺序与数字表示不应产生差异()
    {
        var differences = AiAgentConfigComparer.Compare(
            """{"a":1,"b":{"x":true,"y":[1,2]}}""",
            """{"b":{"y":[1.0,2.0],"x":true},"a":1.0}""");

        Assert.Empty(differences);
    }

    [Fact]
    public void 数组应作为整体值比较且差异路径稳定排序()
    {
        var differences = AiAgentConfigComparer.Compare(
            """{"z":1,"a":{"old":true},"arr":[1,2],"a.b":1}""",
            """{"z":2,"a":{"new":null},"arr":[1,3],"a.b":2}""");

        Assert.Equal(
            ["$.a.new", "$.a.old", "$.arr", "$.z", "$['a.b']"],
            differences.Select(item => item.Path));
        Assert.Equal("added", differences[0].Type);
        Assert.Equal("removed", differences[1].Type);
        Assert.Equal("changed", differences[2].Type);
        Assert.Equal("[1,2]", differences[2].Before!.Value.GetRawText());
        Assert.Equal("[1,3]", differences[2].After!.Value.GetRawText());
        Assert.DoesNotContain(differences, item => item.Path.StartsWith("$.arr[", StringComparison.Ordinal));
    }

    [Fact]
    public void 版本比较应归一快照提示词与关系表知识引用()
    {
        var differences = AiAgentConfigComparer.CompareVersions(
            """{"modelKey":"chat-main","prompt":{"promptKey":"system.assistant","version":1,"content":"正文"},"knowledge":{"recallEnabled":true}}""",
            """{"modelKey":"chat-main","prompt":{"promptKey":"system.assistant","version":1},"knowledge":{"recallEnabled":true,"ids":[9]}}""",
            new AiAgentVersionRefs([8, 7], [], [], []),
            new AiAgentVersionRefs([7, 8], [], [], []));

        Assert.Empty(differences);
    }

    [Fact]
    public void 版本比较应暴露关系表知识引用变化()
    {
        var differences = AiAgentConfigComparer.CompareVersions(
            """{"modelKey":"chat-main","prompt":{"promptKey":"system.assistant","version":1},"knowledge":{"ids":[7]}}""",
            """{"modelKey":"chat-main","prompt":{"promptKey":"system.assistant","version":1},"knowledge":{"ids":[7]}}""",
            new AiAgentVersionRefs([7], [], [], []),
            new AiAgentVersionRefs([8], [], [], []));

        var difference = Assert.Single(differences);
        Assert.Equal("$.knowledge.ids", difference.Path);
        Assert.Equal("changed", difference.Type);
    }

    [Fact]
    public void 版本比较应暴露关系表MCP引用变化()
    {
        var differences = AiAgentConfigComparer.CompareVersions(
            """{"skills":{"toolNames":["search"]}}""",
            """{"skills":{"toolNames":["search"]}}""",
            new AiAgentVersionRefs([], ["9001"], [], []),
            new AiAgentVersionRefs([], ["9002"], [], []));

        var difference = Assert.Single(differences);
        Assert.Equal("$.skills.mcpServerIds", difference.Path);
        Assert.Equal("changed", difference.Type);
    }

    [Fact]
    public void 版本比较应暴露关系表子智能体引用变化()
    {
        var differences = AiAgentConfigComparer.CompareVersions(
            """{"orchestration":{"maxMessages":10}}""",
            """{"orchestration":{"maxMessages":10}}""",
            new AiAgentVersionRefs([], [], [1], []),
            new AiAgentVersionRefs([], [], [2], []));

        var difference = Assert.Single(differences);
        Assert.Equal("$.orchestration.subAgentIds", difference.Path);
        Assert.Equal("changed", difference.Type);
        Assert.Equal("1", difference.Before!.Value.EnumerateArray().Single().GetString());
        Assert.Equal("2", difference.After!.Value.EnumerateArray().Single().GetString());
    }

    [Fact]
    public void 版本比较应将子智能体引用作为字符串避免精度丢失()
    {
        const long subAgentId = 1_761_400_000_000_001_661;
        var differences = AiAgentConfigComparer.CompareVersions(
            """{"orchestration":{}}""",
            """{"orchestration":{}}""",
            new AiAgentVersionRefs([], [], [], []),
            new AiAgentVersionRefs([], [], [subAgentId], []));

        var difference = Assert.Single(differences);
        Assert.Equal("added", difference.Type);
        Assert.Equal(subAgentId.ToString(CultureInfo.InvariantCulture),
            difference.After!.Value.EnumerateArray().Single().GetString());
    }

    [Fact]
    public void 知识雪花标识比较结果必须使用字符串避免前端精度丢失()
    {
        const long knowledgeId = 1_761_400_000_000_001_661;
        var differences = AiAgentConfigComparer.CompareVersions(
            """{"knowledge":{}}""",
            """{"knowledge":{}}""",
            new AiAgentVersionRefs([knowledgeId], [], [], []),
            new AiAgentVersionRefs([knowledgeId + 1], [], [], []));

        var difference = Assert.Single(differences);
        Assert.Equal("$.knowledge.ids", difference.Path);
        Assert.Equal(JsonValueKind.Array, difference.Before!.Value.ValueKind);
        Assert.Equal(JsonValueKind.Array, difference.After!.Value.ValueKind);
        Assert.Equal(knowledgeId.ToString(CultureInfo.InvariantCulture),
            difference.Before.Value.EnumerateArray().Single().GetString());
        Assert.Equal((knowledgeId + 1).ToString(CultureInfo.InvariantCulture),
            difference.After.Value.EnumerateArray().Single().GetString());
    }

    [Fact]
    public void 损坏JSON必须拒绝()
    {
        Assert.Throws<ServiceException>(() => AiAgentConfigComparer.Compare("{", "{}"));
    }
}
