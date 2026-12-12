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

/// <summary>系统默认提示词判定（docs/需求说明-05-AI.md §5.2.3）：槽位 + 内置助手，不支持删除。</summary>
public sealed class AiSystemPromptsTests
{
    [Fact]
    public void 槽位与内置助手提示词应判定为系统默认()
    {
        Assert.True(AiSystemPrompts.IsSystemPrompt(AiBuiltInAgent.SystemAssistantPromptKey));
        Assert.True(AiSystemPrompts.IsSystemPrompt(" system.assistant "));
        Assert.All(AiPromptSlots.All, slot => Assert.True(AiSystemPrompts.IsSystemPrompt(slot.Key)));
    }

    [Fact]
    public void 用户自建提示词不应判定为系统默认()
    {
        Assert.False(AiSystemPrompts.IsSystemPrompt("rag.answer"));
        Assert.False(AiSystemPrompts.IsSystemPrompt("chat.free"));
        Assert.False(AiSystemPrompts.IsSystemPrompt(null));
        Assert.False(AiSystemPrompts.IsSystemPrompt(""));
    }
}
