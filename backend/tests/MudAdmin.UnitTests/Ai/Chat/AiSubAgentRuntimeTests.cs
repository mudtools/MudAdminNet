using Mediator;

using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Ai;
using MudAdmin.SharedKernel.Options;

using NSubstitute;

namespace MudAdmin.UnitTests.Ai.Chat;

/// <summary>
/// 子智能体即工具的运行时护栏：深度上限必须在触达模型前拒绝，
/// 避免递归引用把上下文与配额成倍放大。
/// </summary>
public sealed class AiSubAgentRuntimeTests
{
    [Fact]
    public async Task 引用深度超限应在调用模型前拒绝()
    {
        var client = BuildClient();

        var error = await Assert.ThrowsAsync<AiChatException>(() => client.InvokeSubAgentAsync(
            BuildSubAgent(77), "输入", "session-1_agent_77",
            new AiSubAgentCallContext(9, 9, "session-1", 8)));

        Assert.Equal(AiChatErrorCodes.AgentDepthExceeded, error.ErrorCode);
        Assert.Contains("深度超过上限", error.Message);
    }

    [Fact]
    public async Task 边界深度仍放行交由后续链路处理()
    {
        var client = BuildClient();
        // depth == maxReferenceDepth 允许；这里依赖模型解析失败，只要不是深度错误即说明已越过护栏
        var error = await Assert.ThrowsAnyAsync<Exception>(() => client.InvokeSubAgentAsync(
            BuildSubAgent(77), "输入", "session-1_agent_77",
            new AiSubAgentCallContext(9, 8, "session-1", 8)));

        Assert.IsNotType<AiChatException>(error);
    }

    private static MafAiChatClient BuildClient()
        => new(
            Substitute.For<IAiModelRegistry>(),
            Substitute.For<IAiChatClientProvider>(),
            new AiToolCatalog([], new StubMcpToolSource(), new StubBusinessTools(), new StubGrantProvider()),
            Substitute.For<IAiChatSessionStore>(),
            Substitute.For<IAiUsageStore>(),
            Substitute.For<IAiQuotaResolver>(),
            Substitute.For<IAiQuotaReserver>(),
            Substitute.For<IAiContentMasker>(),
            Substitute.For<IAiContextSummarizer>(),
            Substitute.For<IAiAttachmentContentLoader>(),
            Substitute.For<IAiUserPreferenceStore>(),
            null!,
            Substitute.For<ICurrentUser>(),
            Substitute.For<ICurrentClientDomain>(),
            Substitute.For<IMediator>(),
            TimeProvider.System,
            Substitute.For<IOptionsMonitor<AiOptions>>(),
            NullLoggerFactory.Instance);

    private static AiPublishedAgent BuildSubAgent(long agentId) => new(
        agentId, agentId * 10, $"sub-{agentId}", "数据分析师", "负责取数与报表",
        1, "hash", new AiAgentSnapshot("single", "chat-main",
            new AiAgentPromptSnapshot("system.assistant", 1, "正文"),
            new AiAgentModelParameters(), new AiAgentKnowledgeConfig(),
            new AiAgentSkillsConfig(), new AiAgentOrchestrationConfig(), new AiAgentBasicConfig()),
        []);

    private sealed class StubMcpToolSource : IMcpClientToolSource
    {
        public ValueTask<IReadOnlyList<AIFunction>> GetToolsAsync(CancellationToken ct = default)
            => ValueTask.FromResult<IReadOnlyList<AIFunction>>([]);

        public ValueTask<IReadOnlyList<AiMcpServerTools>> GetToolsByServerAsync(CancellationToken ct = default)
            => ValueTask.FromResult<IReadOnlyList<AiMcpServerTools>>([]);
    }

    private sealed class StubBusinessTools : IAiBusinessToolService
    {
        public Task<string> GetDepartmentTreeJsonAsync(CancellationToken ct = default) => Task.FromResult("{}");

        public Task<string> SearchUsersJsonAsync(string? keyword, int limit = 5, CancellationToken ct = default)
            => Task.FromResult("{}");

        public Task<string> GetDictItemsJsonAsync(string dictType, CancellationToken ct = default)
            => Task.FromResult("{}");
    }

    private sealed class StubGrantProvider : IAiToolGrantProvider
    {
        public Task<IReadOnlySet<string>> GetGrantedToolKeysAsync(IReadOnlyCollection<long> roleIds,
            CancellationToken ct = default)
            => Task.FromResult<IReadOnlySet<string>>(new HashSet<string>(StringComparer.Ordinal));

        public Task<IReadOnlyList<AiToolGrantEntry>> ListAsync(CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<AiToolGrantEntry>>([]);

        public Task ReplaceAsync(string toolKey, IReadOnlyCollection<long> roleIds,
            CancellationToken ct = default)
            => Task.CompletedTask;
    }
}
