using System.Globalization;

using FreeSql;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Application.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.Install;
using MudAdmin.Seeding;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Persistence.FreeSql.Persistence.EntityMappings;
using MudAdmin.Persistence.FreeSql.Persistence.Repositories;
using MudAdmin.Persistence.FreeSql.ReadModels.System;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;

using NSubstitute;

using MudAdmin.UnitTests.Testing.TestDoubles;
using MudAdmin.UnitTests.Testing;
using MudAdmin.Domain.AI;
namespace MudAdmin.UnitTests.Ai.Agent;

public sealed class AiAssetDomainTests
{
    [Fact]
    public void 提示词正文应原样保留且稳定键不可编辑()
    {
        var prompt = SysAiPrompt.Create("system.assistant", "系统助手", "  第一行\n第二行  ", null);

        prompt.UpdateDetails("新名称", "新正文", null);

        Assert.Equal("system.assistant", prompt.PromptKey);
        Assert.Equal("新正文", prompt.Content);
        Assert.Equal(1, prompt.Version);
    }

    [Fact]
    public void 内置智能体不可删除()
    {
        var agent = SysAiAgent.Create(AiBuiltInAgent.SystemAssistantKey, "系统助手", null, null, true);

        Assert.Throws<DomainException>(() => agent.EnsureCanDelete());
    }

    [Fact]
    public void 非草稿版本不可修改且只能从草稿发布()
    {
        var version = SysAiAgentVersion.CreateDraft(1, 1, "{}", AiAgentConfigJson.ComputeHash("{}"));
        version.Publish(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));

        Assert.Throws<DomainException>(() => version.UpdateDraft("{}", AiAgentConfigJson.ComputeHash("{}")));
        Assert.Throws<DomainException>(() => version.Publish(DateTime.UtcNow));
    }
}
