using System.Globalization;

using FreeSql;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

using MudAdmin.Ai.Governance;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Application.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Application.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Persistence.FreeSql.Persistence.EntityMappings;
using MudAdmin.Persistence.FreeSql.Persistence.Repositories;
using MudAdmin.Persistence.FreeSql.ReadModels.System;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

using NSubstitute;

using MudAdmin.UnitTests.Testing.TestDoubles;
using MudAdmin.UnitTests.Testing;
namespace MudAdmin.UnitTests.Ai.Governance;

/// <summary>槽位模板的变量契约（docs/需求说明-05-AI.md §5.1.4）。</summary>
public sealed class PromptTemplateTests
{
    [Fact]
    public void 变量解析应去重且保留首次出现顺序()
    {
        var variables = PromptTemplate.ParseVariables("{{b}} 与 {{ a }} 还有 {{b}}");

        Assert.Equal(["b", "a"], variables);
    }

    [Fact]
    public void 渲染应替换已知变量并原样保留未知变量()
    {
        var rendered = PromptTemplate.Render("生成 {{maxQuestions}} 条，上限 {{maxChars}}，未知 {{xxx}}",
            new Dictionary<string, string> { ["maxQuestions"] = "3", ["maxChars"] = "30" });

        Assert.Equal("生成 3 条，上限 30，未知 {{xxx}}", rendered);
    }

    [Fact]
    public void 槽位校验应拒绝白名单之外的变量()
    {
        var slot = AiPromptSlots.Find(AiPromptSlots.FollowUp)!;

        Assert.Null(PromptTemplate.ValidateSlotVariables(slot, "生成 {{maxQuestions}} 条"));
        var error = PromptTemplate.ValidateSlotVariables(slot, "生成 {{maxQuestions}} 条，{{bogus}}");
        Assert.NotNull(error);
        Assert.Contains("bogus", error);
    }

    [Fact]
    public void 不支持变量的槽位应拒绝任何变量()
    {
        var slot = AiPromptSlots.Find(AiPromptSlots.QueryCondense)!;

        Assert.NotNull(PromptTemplate.ValidateSlotVariables(slot, "使用 {{anything}} 改写"));
    }

    [Fact]
    public void 槽位内置正文应覆盖全部消费点且与常量一致()
    {
        // 4 个既有槽位 + PRD-23 新增：chat.work.plan / chat.work.ask / chat.memory.recall
        Assert.Equal(7, AiPromptSlots.All.Count);
        Assert.All(AiPromptSlots.All, slot => Assert.False(string.IsNullOrWhiteSpace(slot.BuiltInContent)));
        Assert.Contains(AiPromptSlots.All, slot => slot.Key == AiPromptSlots.WorkPlan);
        Assert.Contains(AiPromptSlots.All, slot => slot.Key == AiPromptSlots.WorkAsk);
        Assert.Contains(AiPromptSlots.All, slot => slot.Key == AiPromptSlots.MemoryRecall);
        // 模式协议与记忆召回包装不接受变量：防止注入占位符绕过白名单
        Assert.All(
            AiPromptSlots.All.Where(slot => slot.Key is AiPromptSlots.WorkPlan or AiPromptSlots.WorkAsk
                or AiPromptSlots.MemoryRecall),
            slot => Assert.Empty(slot.Variables));
        // 摘要模板暴露建议字数变量，渲染后必须与改造前的固定文案逐字等价
        Assert.Equal(
            "你是对话摘要器。把用户提供的较早对话压缩为不超过 600 字的中文要点：保留用户的目标、已给出的结论与关键数据，"
            + "省略寒暄与重复内容。只输出摘要正文，不要任何前后缀。",
            PromptTemplate.Render(AiPromptSlots.BuiltIn(AiPromptSlots.ContextSummary),
                new Dictionary<string, string> { ["suggestChars"] = "600" }));
    }
}
