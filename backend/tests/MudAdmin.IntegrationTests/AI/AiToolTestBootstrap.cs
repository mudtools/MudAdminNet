using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using NSubstitute;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Application.AI.Ports;
using MudAdmin.AI;
using MudAdmin.AI.Chat.Turns;
using MudAdmin.AI.Tools;
using MudAdmin.SharedKernel.Options;

using MudAdmin.AI.Tools.Sources;
namespace MudAdmin.IntegrationTests.AI;

/// <summary>集成测试共享：真实工具来源所需的桩端口、授权读取与轮级作用域构造。</summary>
internal static class AiToolTestBootstrap
{
    /// <summary>构造轮级作用域：提案槽位按尝试新建，文档预算独立于通用工具预算。</summary>
    public static AiTurnToolScope CreateScope(string sessionId = "session", long userId = 1,
        AiToolProposalState? state = null)
        => new()
        {
            UserId = userId,
            SessionId = sessionId,
            Proposals = state ?? new AiToolProposalState(),
            DocumentBudget = new AiDocumentTurnBudget(new AiDocumentToolOptions()),
            SkillResourceBudget = new AiSkillResourceTurnBudget(new AiSkillOptions()),
            SkillResourceCache = new Dictionary<string, (long Bytes, string Content)>(),
            Retrieval = new AiRetrievalLedger()
        };

    public static IOptionsMonitor<AiOptions> OptionsMonitor(AiOptions? options = null)
    {
        var monitor = Substitute.For<IOptionsMonitor<AiOptions>>();
        monitor.CurrentValue.Returns(options ?? new AiOptions());
        return monitor;
    }

    public static ILogger<T> NullLog<T>() => NullLogger<T>.Instance;
}

/// <summary>MCP 客户端桩：按服务分组返回外部工具。</summary>
internal sealed class StubMcpClientToolSource(IReadOnlyList<AiMcpServerTools>? groups = null) : IMcpClientToolSource
{
    public ValueTask<IReadOnlyList<AIFunction>> GetToolsAsync(CancellationToken ct = default)
        => ValueTask.FromResult<IReadOnlyList<AIFunction>>(groups?.SelectMany(group => group.Tools).ToArray() ?? []);

    public ValueTask<IReadOnlyList<AiMcpServerTools>> GetToolsByServerAsync(CancellationToken ct = default)
        => ValueTask.FromResult<IReadOnlyList<AiMcpServerTools>>(groups ?? []);
}

/// <summary>业务只读工具桩：固定返回空 JSON，仅验证登记口径。</summary>
internal sealed class StubBusinessToolService : IAiBusinessToolService
{
    public Task<string> GetDepartmentTreeJsonAsync(CancellationToken ct = default) => Task.FromResult("{}");

    public Task<string> SearchUsersJsonAsync(string? keyword, int limit = 5, CancellationToken ct = default)
        => Task.FromResult("{}");

    public Task<string> GetDictItemsJsonAsync(string dictType, CancellationToken ct = default)
        => Task.FromResult("{}");
}

/// <summary>授权读取桩：内存授权集合 + 覆盖式保存留痕。</summary>
internal sealed class StubToolGrantProvider(IReadOnlyList<string> granted,
    IReadOnlyList<AiToolGrantEntry>? entries = null) : IAiToolGrantProvider
{
    public List<(string ToolKey, IReadOnlyList<long> RoleIds)> Saved { get; } = [];

    public Task<IReadOnlySet<string>> GetGrantedToolKeysAsync(IReadOnlyCollection<long> roleIds,
        CancellationToken ct = default)
        => Task.FromResult<IReadOnlySet<string>>(granted.ToHashSet(StringComparer.Ordinal));

    public Task<IReadOnlyList<AiToolGrantEntry>> ListAsync(CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<AiToolGrantEntry>>(entries ?? []);

    public Task ReplaceAsync(string toolKey, IReadOnlyCollection<long> roleIds,
        CancellationToken ct = default)
    {
        Saved.Add((toolKey, roleIds.ToList()));
        return Task.CompletedTask;
    }

    public Task<AiToolGrantDeltaSummary> ApplyDeltasAsync(IReadOnlyCollection<AiToolGrantDelta> deltas,
        CancellationToken ct = default)
        => Task.FromResult(new AiToolGrantDeltaSummary(0, 0, 0));
}
