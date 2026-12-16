using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Domain.System;

namespace MudAdmin.Ai;

/// <summary>
/// 额度解析器：把「用户 + 会话角色/部门 × 模型」解析为当日生效的 {次数上限, token 上限}。
/// <para>
/// 优先级：用户直配（具体 &gt; 通配）&gt; 组织/授权层取严（部门链就近候选 + 全部角色候选，按维度取 min）
/// &gt; 全局默认（具体 &gt; 通配）&gt; 模型默认。0 = 不限，不参与 min 且两维独立。
/// 进程内快照 TTL 60 秒 + 变更广播失效；库异常时沿用最后一次成功快照（与模型注册表同口径）。
/// </para>
/// </summary>
public sealed partial class AiQuotaResolver(
    IServiceScopeFactory scopeFactory,
    IAiModelRegistry modelRegistry,
    IPubSubBus bus,
    ILogger<AiQuotaResolver> logger) : IAiQuotaResolver, IDisposable
{
    /// <summary>额度变更广播通道（订阅方只清本地快照，不再二次广播）</summary>
    public const string ChangedChannel = "ai:quota:changed";

    private static readonly TimeSpan CacheTtl = TimeSpan.FromSeconds(60);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private volatile IReadOnlyList<AiQuotaEntry>? _snapshot;
    private DateTimeOffset _loadedAt;

    /// <summary>最后一次成功加载的快照（库抖动时优先服务，而不是让对话直接失败）</summary>
    private volatile IReadOnlyList<AiQuotaEntry>? _lastGood;

    public async Task<AiQuotaLimit> ResolveAsync(AiQuotaSubject subject, string modelKey, bool explain = false,
        CancellationToken ct = default)
    {
        var entries = await GetSnapshotAsync(ct);
        var model = await modelRegistry.FindAsync(modelKey, ct);

        var userHit = FindUser(entries, subject.UserId, modelKey);
        var organization = await ResolveOrganizationAsync(entries, subject, modelKey, ct);
        var globalHit = FindGlobal(entries, modelKey);

        var limit = ResolveMain(userHit, organization, globalHit, model);
        return explain
            ? limit with { Contributors = BuildContributors(userHit, organization, globalHit, limit, model, modelKey) }
            : limit;
    }

    /// <summary>本机快照失效并广播其它节点（由写命令调用；广播失败仅告警，TTL 兜底）</summary>
    public void Invalidate()
    {
        _snapshot = null;
        _ = BroadcastAsync();
    }

    /// <summary>只清本机快照（订阅方调用，避免广播回声）</summary>
    public void InvalidateLocal() => _snapshot = null;

    /// <summary>容器关闭时释放快照加载信号量。</summary>
    public void Dispose() => _gate.Dispose();

    /// <summary>主结果：用户直配短路 → 组织层取严 → 全局默认 → 模型默认。</summary>
    private static AiQuotaLimit ResolveMain(UserHit? userHit, OrganizationLayer organization, EntryHit? globalHit,
        AiModelDescriptor? model)
    {
        if (userHit is not null)
        {
            return new AiQuotaLimit(userHit.Entry.DailyCallLimit, userHit.Entry.DailyTokenLimit, userHit.Source);
        }

        if (organization.Candidates.Count > 0)
        {
            return new AiQuotaLimit(organization.CallLimit, organization.TokenLimit, organization.Source);
        }

        if (globalHit is not null)
        {
            return new AiQuotaLimit(globalHit.Entry.DailyCallLimit, globalHit.Entry.DailyTokenLimit, globalHit.Source);
        }

        return new AiQuotaLimit(model?.DailyCallLimit ?? 0, model?.DailyTokenLimit ?? 0, AiQuotaSource.ModelDefault);
    }

    /// <summary>
    /// 组织/授权层：部门链就近候选（具体 &gt; 通配）+ 全部角色候选（每个角色具体 &gt; 通配），
    /// 按维度分别取最小正数；0 = 不限不参与 min。
    /// </summary>
    private async Task<OrganizationLayer> ResolveOrganizationAsync(IReadOnlyList<AiQuotaEntry> entries,
        AiQuotaSubject subject, string modelKey, CancellationToken ct)
    {
        var candidates = new List<Candidate>();

        if (subject.DeptId is > 0)
        {
            var chain = await GetDeptChainAsync(subject.DeptId.Value, ct);
            var dept = FindAlongChain(entries, chain, modelKey);
            if (dept is not null)
            {
                candidates.Add(new Candidate(dept.Entry, dept.Source));
            }
        }

        foreach (var roleId in (subject.RoleIds ?? []).Distinct())
        {
            var role = FindBySubject(entries, SysAiQuotaAssignment.RoleSubjectType, roleId, modelKey);
            if (role is not null)
            {
                candidates.Add(new Candidate(role.Entry, role.Source));
            }
        }

        if (candidates.Count == 0)
        {
            return OrganizationLayer.Empty;
        }

        var callLimit = MinPositive(candidates.Select(c => c.Entry.DailyCallLimit));
        var tokenLimit = MinPositive(candidates.Select(c => c.Entry.DailyTokenLimit));

        // 稳定 tie-break：部门 &gt; 角色、具体 &gt; 通配、Id 升序，保证同一输入永远同一来源
        var ordered = candidates
            .OrderBy(c => c.Entry.SubjectType == SysAiQuotaAssignment.DeptSubjectType ? 0 : 1)
            .ThenBy(c => string.IsNullOrEmpty(c.Entry.ModelKey) ? 1 : 0)
            .ThenBy(c => c.Entry.Id)
            .ToList();

        var primary = ordered.FirstOrDefault(c =>
            c.Entry.DailyCallLimit == callLimit && c.Entry.DailyTokenLimit == tokenLimit);
        if (primary is null)
        {
            primary = ordered.FirstOrDefault(c => callLimit > 0 && c.Entry.DailyCallLimit == callLimit);
        }

        if (primary is null)
        {
            primary = ordered.FirstOrDefault(c => tokenLimit > 0 && c.Entry.DailyTokenLimit == tokenLimit);
        }

        if (primary is null)
        {
            primary = ordered[0];
        }

        return new OrganizationLayer(candidates, callLimit, tokenLimit, primary.Source);
    }

    /// <summary>试算候选列表：用户直配 / 部门 / 每个角色 / 全局默认 / 模型默认，逐维标注是否生效。</summary>
    private static IReadOnlyList<AiQuotaContributorVo> BuildContributors(UserHit? userHit,
        OrganizationLayer organization, EntryHit? globalHit, AiQuotaLimit limit, AiModelDescriptor? model,
        string modelKey)
    {
        var contributors = new List<AiQuotaContributorVo>();
        if (userHit is not null)
        {
            contributors.Add(Contributor(userHit.Entry, userHit.Source, limit));
        }

        foreach (var candidate in organization.Candidates)
        {
            contributors.Add(Contributor(candidate.Entry, candidate.Source, limit));
        }

        if (globalHit is not null)
        {
            contributors.Add(Contributor(globalHit.Entry, globalHit.Source, limit));
        }

        contributors.Add(new AiQuotaContributorVo
        {
            Source = AiQuotaSources.ToCode(AiQuotaSource.ModelDefault),
            SourceName = AiQuotaSources.ToDisplayName(AiQuotaSource.ModelDefault),
            SubjectType = AiQuotaSubjectType.Global.ToString(),
            SubjectId = 0,
            SubjectName = modelKey,
            CallLimit = model?.DailyCallLimit ?? 0,
            TokenLimit = model?.DailyTokenLimit ?? 0,
            AppliedCall = limit.Source == AiQuotaSource.ModelDefault && (model?.DailyCallLimit ?? 0) > 0,
            AppliedToken = limit.Source == AiQuotaSource.ModelDefault && (model?.DailyTokenLimit ?? 0) > 0
        });

        return contributors;
    }

    /// <summary>单条候选的生效标注：只有「同一来源层 + 数值等于最终值」才视为决定该维度。</summary>
    private static AiQuotaContributorVo Contributor(AiQuotaEntry entry, AiQuotaSource source, AiQuotaLimit limit)
        => new()
        {
            Source = AiQuotaSources.ToCode(source),
            SourceName = AiQuotaSources.ToDisplayName(source),
            SubjectType = AiQuotaSources.ToSubjectType(source).ToString(),
            SubjectId = entry.SubjectId,
            CallLimit = entry.DailyCallLimit,
            TokenLimit = entry.DailyTokenLimit,
            AppliedCall = SameFamily(source, limit.Source) && entry.DailyCallLimit > 0
                          && entry.DailyCallLimit == limit.CallLimit,
            AppliedToken = SameFamily(source, limit.Source) && entry.DailyTokenLimit > 0
                           && entry.DailyTokenLimit == limit.TokenLimit
        };

    private static bool SameFamily(AiQuotaSource candidate, AiQuotaSource final)
        => AiQuotaSources.ToSubjectType(candidate) == AiQuotaSources.ToSubjectType(final);

    /// <summary>用户直配：具体优先，其次通配；命中即终止（组织层再严也不改写）。</summary>
    private static UserHit? FindUser(IReadOnlyList<AiQuotaEntry> entries, long userId, string modelKey)
    {
        var specific = Find(entries, SysAiQuotaAssignment.UserSubjectType, userId, modelKey);
        if (specific is not null)
        {
            return new UserHit(specific, AiQuotaSource.UserSpecific);
        }

        var wildcard = Find(entries, SysAiQuotaAssignment.UserSubjectType, userId,
            SysAiQuotaAssignment.WildcardModelKey);
        return wildcard is null ? null : new UserHit(wildcard, AiQuotaSource.UserWildcard);
    }

    /// <summary>全局默认：具体优先，其次通配（主体 ID 固定 0）。</summary>
    private static EntryHit? FindGlobal(IReadOnlyList<AiQuotaEntry> entries, string modelKey)
    {
        var specific = Find(entries, SysAiQuotaAssignment.GlobalSubjectType,
            SysAiQuotaAssignment.GlobalSubjectId, modelKey);
        if (specific is not null)
        {
            return new EntryHit(specific, AiQuotaSource.GlobalSpecific);
        }

        var wildcard = Find(entries, SysAiQuotaAssignment.GlobalSubjectType,
            SysAiQuotaAssignment.GlobalSubjectId, SysAiQuotaAssignment.WildcardModelKey);
        return wildcard is null ? null : new EntryHit(wildcard, AiQuotaSource.GlobalWildcard);
    }

    /// <summary>部门链：先整条链找具体模型，再整条链找通配，均从近到远命中即停。</summary>
    private static EntryHit? FindAlongChain(IReadOnlyList<AiQuotaEntry> entries, IReadOnlyList<long> chain,
        string modelKey)
    {
        foreach (var deptId in chain)
        {
            var specific = Find(entries, SysAiQuotaAssignment.DeptSubjectType, deptId, modelKey);
            if (specific is not null)
            {
                return new EntryHit(specific, AiQuotaSource.DeptSpecific);
            }
        }

        foreach (var deptId in chain)
        {
            var wildcard = Find(entries, SysAiQuotaAssignment.DeptSubjectType, deptId,
                SysAiQuotaAssignment.WildcardModelKey);
            if (wildcard is not null)
            {
                return new EntryHit(wildcard, AiQuotaSource.DeptWildcard);
            }
        }

        return null;
    }

    /// <summary>某个主体在某模型下的命中：具体模型优先，其次该主体的通配。</summary>
    private static EntryHit? FindBySubject(IReadOnlyList<AiQuotaEntry> entries, string subjectType, long subjectId,
        string modelKey)
    {
        var specific = Find(entries, subjectType, subjectId, modelKey);
        if (specific is not null)
        {
            return new EntryHit(specific, subjectType == SysAiQuotaAssignment.RoleSubjectType
                ? AiQuotaSource.RoleSpecific
                : AiQuotaSource.DeptSpecific);
        }

        var wildcard = Find(entries, subjectType, subjectId, SysAiQuotaAssignment.WildcardModelKey);
        return wildcard is null
            ? null
            : new EntryHit(wildcard, subjectType == SysAiQuotaAssignment.RoleSubjectType
                ? AiQuotaSource.RoleWildcard
                : AiQuotaSource.DeptWildcard);
    }

    private static AiQuotaEntry? Find(IReadOnlyList<AiQuotaEntry> entries, string subjectType, long subjectId,
        string modelKey)
        => entries.FirstOrDefault(entry =>
            string.Equals(entry.SubjectType, subjectType, StringComparison.Ordinal)
            && entry.SubjectId == subjectId
            && string.Equals(entry.ModelKey, modelKey, StringComparison.Ordinal));

    private static int MinPositive(IEnumerable<int> values)
    {
        var positives = values.Where(value => value > 0).ToArray();
        return positives.Length == 0 ? 0 : positives.Min();
    }

    private async Task<IReadOnlyList<long>> GetDeptChainAsync(long deptId, CancellationToken ct)
    {
        try
        {
            // 解析器是单例快照，目录端口是 Scoped：与额度快照同在一个作用域内解析，避免 singleton 捕获 scoped
            await using var scope = scopeFactory.CreateAsyncScope();
            var directory = scope.ServiceProvider.GetRequiredService<ISystemDirectory>();
            return await directory.GetDeptChainAsync(deptId, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // 部门链读取失败：退化为只看主部门，不影响用户级/角色级/全局额度继续生效
            Log.LogDeptChainFallback(logger, ex, deptId);
            return [deptId];
        }
    }

    private async Task<IReadOnlyList<AiQuotaEntry>> GetSnapshotAsync(CancellationToken ct)
    {
        if (_snapshot is not null && IsFresh())
        {
            return _snapshot;
        }

        await _gate.WaitAsync(ct);
        try
        {
            if (_snapshot is not null && IsFresh())
            {
                return _snapshot;
            }

            var loaded = await LoadAsync(ct);
            _snapshot = loaded;
            _lastGood = loaded;
            _loadedAt = DateTimeOffset.UtcNow;
            return loaded;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            var fallback = _snapshot ?? _lastGood;
            if (fallback is not null)
            {
                Log.LogSnapshotFallback(logger, ex, fallback.Count, (int)(DateTimeOffset.UtcNow - _loadedAt).TotalSeconds);
                return fallback;
            }

            Log.LogSnapshotUnavailable(logger, ex);
            throw new ServiceException("AI 额度配置读取失败，请稍后重试");
        }
        finally
        {
            _gate.Release();
        }
    }

    private bool IsFresh() => DateTimeOffset.UtcNow - _loadedAt < CacheTtl;

    private async Task<IReadOnlyList<AiQuotaEntry>> LoadAsync(CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<IAiQuotaStore>();
        return await store.ListAllAsync(ct);
    }

    private async Task BroadcastAsync()
    {
        try
        {
            await bus.PublishAsync(ChangedChannel, Environment.MachineName);
        }
        catch (Exception ex)
        {
            Log.LogBroadcastFailed(logger, ex, (int)CacheTtl.TotalSeconds);
        }
    }

    /// <summary>用户直配命中（值 + 来源档位）</summary>
    private sealed record UserHit(AiQuotaEntry Entry, AiQuotaSource Source);

    /// <summary>单条候选命中（值 + 来源档位）</summary>
    private sealed record EntryHit(AiQuotaEntry Entry, AiQuotaSource Source);

    /// <summary>组织/授权层候选与取严结果</summary>
    private sealed record Candidate(AiQuotaEntry Entry, AiQuotaSource Source);

    private sealed record OrganizationLayer(
        IReadOnlyList<Candidate> Candidates,
        int CallLimit,
        int TokenLimit,
        AiQuotaSource Source)
    {
        public static OrganizationLayer Empty { get; } = new([], 0, 0, AiQuotaSource.ModelDefault);
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "AI 额度配置读取失败，沿用 {Count} 条缓存快照（{Age} 秒前加载）")]
        public static partial void LogSnapshotFallback(ILogger logger, Exception exception, int count, int age);

        [LoggerMessage(Level = LogLevel.Error, Message = "AI 额度配置读取失败且无可用快照")]
        public static partial void LogSnapshotUnavailable(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "部门链读取失败（部门 {DeptId}），本次仅按主部门匹配部门级额度")]
        public static partial void LogDeptChainFallback(ILogger logger, Exception exception, long deptId);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "AI 额度变更广播失败：其它节点将在 {TtlSeconds} 秒内通过快照 TTL 收敛")]
        public static partial void LogBroadcastFailed(ILogger logger, Exception exception, int ttlSeconds);
    }
}
