using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Mediator;

using MudAdmin.Api.Contracts.Auth;
using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.OrgSync;
using MudAdmin.Api.Contracts.Translation;
using MudAdmin.Modules.OrgSync.Application.Ports;
using MudAdmin.Modules.OrgSync.Domain;
using MudAdmin.Modules.OrgSync.Dtos;
using MudAdmin.Modules.OrgSync.Options;
using MudAdmin.SharedKernel.Attributes;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Modules.OrgSync.Application;

/// <summary>
/// 同步执行器：拉取三方快照 → 账号决策 → 计划 → 按块应用 → 回写绑定与运行记录。
/// 外部 HTTP 全在事务外；每个写入命令自带事务；dry-run 不写任何表。
/// </summary>
public sealed partial class OrgSyncExecutor(
    IServiceProvider services,
    IOrgSyncSourceRepository sourceRepository,
    IOrgSyncBindingRepository bindingRepository,
    IOrgSyncRunRepository runRepository,
    IOrgAccountQueries accountQueries,
    OrgSyncAccountPolicy accountPolicy,
    IMediator mediator,
    ICacheStore cache,
    ITranslationCacheInvalidator translationCache,
    IUserSessionManager sessionManager,
    TimeProvider timeProvider,
    IOptions<OrgSyncOptions> options,
    ILogger<OrgSyncExecutor> logger)
{
    /// <summary>触发类型：人工</summary>
    public const string TriggerManual = "manual";

    /// <summary>触发类型：定时</summary>
    public const string TriggerScheduled = "scheduled";

    /// <summary>部门外部对象类型</summary>
    public const string ExternalTypeDept = "dept";

    /// <summary>用户外部对象类型</summary>
    public const string ExternalTypeUser = "user";

    public async Task<OrgSyncRunResult> RunAsync(long sourceId, string triggerType, bool? dryRun,
        CancellationToken ct = default)
    {
        var source = await sourceRepository.GetByIdAsync(sourceId, ct)
            ?? throw new ServiceException("同步源不存在或已删除");
        if (!source.IsEnabled)
        {
            throw new ServiceException("同步源已停用，无法执行同步");
        }

        var providerCode = ProviderOf(source.Source);
        var provider = services.GetKeyedService<IOrgSyncProvider>(providerCode)
            ?? throw new ServiceException($"未找到同步源对应的 Provider：{providerCode}");
        var settings = options.Value;
        var isDryRun = dryRun ?? settings.DryRunDefault;
        var startedAt = timeProvider.GetUtcNow().UtcDateTime;
        Log.Started(logger, source.Source, source.DisplayName, triggerType, isDryRun);

        // 1. 拉取快照（事务外，任一步失败直接终止，不落半成品）
        var (depts, users) = await FetchSnapshotAsync(source, provider, ct);

        // 2. 账号决策 + 计划（纯函数部分）
        var sourceBindings = await bindingRepository.ListBySourceAsync(source.Source, ct);
        var boundDepts = sourceBindings.Where(b => b.ExternalType == ExternalTypeDept).ToList();
        var boundUsers = sourceBindings.Where(b => b.ExternalType == ExternalTypeUser).ToList();

        var context = await BuildContextAsync(source, users, boundDepts, boundUsers, ct);
        var decisions = await accountPolicy.DecideAsync(context with { Users = users }, ct);
        var (planned, missedBindings) = await PlanAsync(source, depts, decisions, boundDepts, settings, ct);
        var (plan, touched) = FilterUnchanged(planned, boundDepts, boundUsers);

        if (isDryRun)
        {
            Log.DryRunDone(logger, plan.Counts["dept_create"], plan.Counts["user_create"]);
            return new OrgSyncRunResult(null, true, plan.Counts, plan.Warnings);
        }

        // 漏见计数必须落库，否则宽限与孤儿停用永远不可达；dry-run 保持零副作用
        foreach (var binding in missedBindings)
        {
            if (!touched.Contains(binding))
            {
                touched.Add(binding);
            }
        }

        foreach (var binding in touched)
        {
            await bindingRepository.UpdateAsync(binding, ct);
        }

        // 3. 落运行记录（dry-run 不写）
        var run = OrgSyncRun.Create(sourceId, triggerType, false);
        run.MarkRunning(startedAt);
        var runId = await runRepository.AddAsync(run, ct);

        try
        {
            var (counts, appliedWarnings, logs) = await ApplyAsync(source, plan, boundDepts, boundUsers, runId, ct);
            if (logs.Count > 0)
            {
                await runRepository.AddLogsAsync(logs, ct);
            }

            var finishedAt = timeProvider.GetUtcNow().UtcDateTime;
            run.MarkSuccess(finishedAt, Serialize(plan.Counts), Serialize(counts));
            await runRepository.UpdateAsync(run, ct);
            if (counts["dept_create"] > 0 || counts["dept_update"] > 0 || counts["dept_disable"] > 0)
            {
                await cache.IncrementAsync(CacheConstants.DeptScopeVersionKey, ct: ct);
            }

            Log.Succeeded(logger, runId, counts["user_create"], counts["user_update"]);
            return new OrgSyncRunResult(runId, false, counts, [.. plan.Warnings, .. appliedWarnings]);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            var finishedAt = timeProvider.GetUtcNow().UtcDateTime;
            run.MarkFailed(finishedAt, ex.Message);
            await runRepository.UpdateAsync(run, ct);
            Log.Failed(logger, runId, ex.Message);
            throw new ServiceException($"组织同步失败：{ex.Message}");
        }
    }

    private async Task<(IReadOnlyList<OrgDeptNode> Depts, IReadOnlyList<OrgUserNode> Users)> FetchSnapshotAsync(
        OrgSyncSource source, IOrgSyncProvider provider, CancellationToken ct)
    {
        var connection = new OrgSyncProviderConnection(source.Source, source.DisplayName, source.AppId,
            source.AppSecret, source.SyncDepts, source.SyncUsers, source.ScopeConfig);
        var depts = new List<OrgDeptNode>();
        var users = new List<OrgUserNode>();
        string? pageToken = null;
        do
        {
            var snapshot = await provider.FetchChunkAsync(connection, pageToken, ct);
            if (source.SyncDepts)
            {
                depts.AddRange(snapshot.Depts);
            }

            if (source.SyncUsers)
            {
                users.AddRange(snapshot.Users);
            }

            pageToken = snapshot.NextPageToken;
        } while (!string.IsNullOrEmpty(pageToken));

        // 跨页/跨部门重复的外部对象在此收敛，保证指纹与绑定统计稳定
        return (OrgSnapshotMerger.MergeDepts(depts), OrgSnapshotMerger.MergeUsers(users));
    }

    private async Task<OrgAccountContext> BuildContextAsync(OrgSyncSource source,
        IReadOnlyList<OrgUserNode> users, IReadOnlyList<OrgSyncBinding> boundDepts,
        IReadOnlyList<OrgSyncBinding> boundUsers, CancellationToken ct)
    {
        var deptLocalIds = boundDepts.ToDictionary(b => b.ExternalId, b => b.LocalId);
        var deptPaths = await accountQueries.ListDeptPathsAsync(deptLocalIds.Values.Distinct(), ct);
        var pathByExternalId = new Dictionary<string, string>();
        foreach (var (externalId, localId) in deptLocalIds)
        {
            if (deptPaths.TryGetValue(localId, out var path))
            {
                pathByExternalId[externalId] = path;
            }
        }

        var userNames = users.Select(u => Normalize(u.UserName)).Where(v => v.Length > 0).Distinct().ToArray();
        var nickNames = users.Select(u => Normalize(u.NickName)).Where(v => v.Length > 0).Distinct().ToArray();
        var employeeNos = users.Select(u => Normalize(u.EmployeeNo)).Where(v => v.Length > 0).Distinct().ToArray();

        var idsByName = await accountQueries.ResolveUserIdsByNamesAsync(userNames, ct);
        var idsByNick = await accountQueries.ResolveUserIdsByNickNamesAsync(nickNames, ct);
        var idsByEmployeeNo = await accountQueries.ResolveUserIdsByEmployeeNosAsync(employeeNos, ct);
        var userPaths = await accountQueries.ListDeptPathsAsync(
            idsByName.Values.Concat(idsByNick.Values).Distinct(), ct);

        return new OrgAccountContext(
            source.Source,
            ProviderOf(source.Source),
            users,
            boundUsers.Where(b => b.ExternalId.Length > 0).ToDictionary(b => $"user|{b.ExternalId}", b => b.LocalId),
            boundUsers.Where(b => !string.IsNullOrWhiteSpace(b.UnionId))
                .GroupBy(b => b.UnionId!)
                .ToDictionary(g => g.Key, g => g.First().LocalId),
            idsByEmployeeNo,
            BuildKeyed(idsByNick, userPaths),
            BuildKeyed(idsByName, userPaths),
            idsByName,
            idsByNick,
            pathByExternalId.ToDictionary(p => p.Value, p => deptLocalIds[p.Key]),
            pathByExternalId,
            boundUsers.Where(b => b.ExternalId.Length > 0).ToDictionary(b => b.ExternalId, b => b.LocalId));
    }

    private static IReadOnlyDictionary<string, long> BuildKeyed(IReadOnlyDictionary<string, long> idsByValue,
        IReadOnlyDictionary<long, string> userPaths)
    {
        var result = new Dictionary<string, long>();
        foreach (var (value, userId) in idsByValue)
        {
            if (userPaths.TryGetValue(userId, out var path))
            {
                result[$"user|{value}|{path}"] = userId;
            }
        }

        return result;
    }

    private async Task<(OrgSyncPlan Plan, List<OrgSyncBinding> Missed)> PlanAsync(OrgSyncSource source,
        IReadOnlyList<OrgDeptNode> depts, IReadOnlyList<OrgUserDecision> decisions,
        IReadOnlyList<OrgSyncBinding> boundDepts, OrgSyncOptions settings, CancellationToken ct)
    {
        // Planner 的绑定键约定为 "dept|{externalId}"，Executor 必须按同一约定构造
        var localIdsByExternalId = boundDepts.ToDictionary(b => b.ExternalId, b => b.LocalId);
        var deptBindings = localIdsByExternalId.ToDictionary(p => $"dept|{p.Key}", p => p.Value);
        var grace = Math.Max(settings.OrphanGraceRuns, 1);
        var present = depts.Select(d => d.ExternalDeptId).ToHashSet(StringComparer.Ordinal);
        var candidates = new List<string>();
        var missed = new List<OrgSyncBinding>();

        // 关闭部门同步时快照必然为空，不能据此判定全部绑定对象缺失
        if (source.SyncDepts)
        {
            foreach (var binding in boundDepts.OrderBy(b => b.ExternalId, StringComparer.Ordinal))
            {
                if (present.Contains(binding.ExternalId))
                {
                    continue;
                }

                binding.MarkMissed();
                missed.Add(binding);
                // 宽限未满：本次不作为孤儿候选，避免分页漏页直接停用本地部门
                if (binding.MissCount < grace && binding.LocalId != 0)
                {
                    continue;
                }

                candidates.Add(binding.ExternalId);
            }
        }

        var loadIds = localIdsByExternalId.Values
            .Concat(candidates.Select(id => localIdsByExternalId.GetValueOrDefault(id)))
            .Where(id => id != 0)
            .Distinct()
            .ToArray();
        var load = await accountQueries.GetDeptLoadAsync(loadIds, ct);
        var plan = OrgSyncPlanner.Plan(new OrgSyncPlanRequest(
            source.Source,
            false,
            settings.NormalizedChunkSize,
            depts,
            decisions,
            deptBindings,
            candidates,
            load.ToDictionary(p => p.Key, p => p.Value.ChildCount),
            load.ToDictionary(p => p.Key, p => p.Value.UserCount)));
        return (plan, missed);
    }

    /// <summary>
    /// 幂等过滤：绑定指纹与本次计算一致的对象直接从计划中剔除（二次同步 0 变更），
    /// 同时清零漏见计数并刷新同步时间；被剔除对象的告警不丢失。
    /// </summary>
    private (OrgSyncPlan Plan, List<OrgSyncBinding> Touched) FilterUnchanged(OrgSyncPlan plan,
        IReadOnlyList<OrgSyncBinding> boundDepts, IReadOnlyList<OrgSyncBinding> boundUsers)
    {
        var deptFingerprint = boundDepts
            .Where(b => !string.IsNullOrEmpty(b.Fingerprint))
            .ToDictionary(b => b.ExternalId, b => b.Fingerprint!);
        var userFingerprint = boundUsers
            .Where(b => !string.IsNullOrEmpty(b.Fingerprint))
            .ToDictionary(b => b.ExternalId, b => b.Fingerprint!);
        var syncTime = timeProvider.GetUtcNow().UtcDateTime;
        var touched = new List<OrgSyncBinding>();

        var ops = new List<OrgSyncPlanOp>();
        var counts = OrgSyncPlanner.CountKeys.ToDictionary(key => key, _ => 0);
        counts["skip"] = plan.Counts["skip"];
        foreach (var op in plan.Ops)
        {
            switch (op)
            {
                case DeptUpsertOp deptOp:
                {
                    var fingerprint = OrgSyncFingerprints.OfDept(deptOp.Node, deptOp.ParentExternalDeptId);
                    if (deptFingerprint.TryGetValue(deptOp.ExternalDeptId, out var stored) && stored == fingerprint)
                    {
                        TouchSeen(boundDepts, ExternalTypeDept, deptOp.ExternalDeptId, syncTime, touched);
                        break;
                    }

                    counts[deptOp.LocalDeptId is null ? "dept_create" : "dept_update"]++;
                    ops.Add(op);
                    break;
                }

                case UserBatchOp batchOp:
                {
                    var kept = new List<OrgUserDecision>();
                    foreach (var decision in batchOp.Items)
                    {
                        var fingerprint = OrgSyncFingerprints.OfUser(decision);
                        if (userFingerprint.TryGetValue(decision.Node.ExternalUserId, out var stored) &&
                            stored == fingerprint)
                        {
                            TouchSeen(boundUsers, ExternalTypeUser, decision.Node.ExternalUserId, syncTime, touched);
                            continue;
                        }

                        counts[decision.LocalUserId is null ? "user_create" : "user_update"]++;
                        kept.Add(decision);
                    }

                    if (kept.Count > 0)
                    {
                        ops.Add(batchOp with { Items = kept });
                    }

                    break;
                }

                case DeptDisableOp:
                    counts["dept_disable"]++;
                    ops.Add(op);
                    break;

                case UserDisableOp:
                    counts["user_disable"]++;
                    ops.Add(op);
                    break;
            }
        }

        return (plan with { Ops = ops, Counts = counts }, touched);
    }

    private static void TouchSeen(IReadOnlyList<OrgSyncBinding> bindings, string externalType, string externalId,
        DateTime syncTime, List<OrgSyncBinding> touched)
    {
        foreach (var binding in bindings)
        {
            if (binding.ExternalType == externalType && binding.ExternalId == externalId)
            {
                binding.MarkSeen(binding.Fingerprint, syncTime);
                touched.Add(binding);
                return;
            }
        }
    }

    private async Task<ApplyOutcome> ApplyAsync(OrgSyncSource source, OrgSyncPlan plan,
        IReadOnlyList<OrgSyncBinding> boundDepts, IReadOnlyList<OrgSyncBinding> boundUsers, long runId,
        CancellationToken ct)
    {
        var deptLocalIds = boundDepts.ToDictionary(b => b.ExternalId, b => b.LocalId);
        var userLocalIds = boundUsers.ToDictionary(b => b.ExternalId, b => b.LocalId);
        var counts = OrgSyncPlanner.CountKeys.ToDictionary(key => key, _ => 0);
        var warnings = new List<string>();
        var logs = new List<OrgSyncItemLog>();
        var disableDepts = new List<(long DeptId, string Name)>();
        var disableUsers = new List<(long UserId, string UserName)>();
        // 收尾统一失效：翻译缓存按批一次调用，会话仅刷新已存在账号（新建无会话）
        var translationUserIds = new List<long>();
        var refreshUserIds = new List<long>();

        foreach (var op in plan.Ops)
        {
            ct.ThrowIfCancellationRequested();
            switch (op)
            {
                case DeptUpsertOp deptOp:
                {
                    var parentLocalId = deptOp.ParentExternalDeptId is not null &&
                                        deptLocalIds.TryGetValue(deptOp.ParentExternalDeptId, out var parent)
                        ? parent
                        : 0;
                    var leaderLocalId = deptOp.Node.LeaderExternalUserId is not null &&
                                        userLocalIds.TryGetValue(deptOp.Node.LeaderExternalUserId, out var leader)
                        ? leader
                        : (long?)null;
                    var upsert = new OrgDeptUpsert(
                        deptOp.LocalDeptId,
                        parentLocalId,
                        deptOp.Node.Name,
                        deptOp.Node.OrderNum,
                        leaderLocalId,
                        deptOp.Node.Phone,
                        deptOp.Node.Email,
                        deptOp.Node.Enabled);
                    var write = new OrgSyncBindingWrite(ExternalTypeDept, deptOp.ExternalDeptId, null,
                        deptOp.LocalDeptId ?? 0, OrgSyncFingerprints.OfDept(deptOp.Node, deptOp.ParentExternalDeptId));
                    try
                    {
                        var localId = await mediator.Send(new OrgSyncDeptApplyCommand(source.Source, upsert, write), ct);
                        deptLocalIds[deptOp.ExternalDeptId] = localId;
                        counts["dept_create"] += upsert.LocalDeptId is null ? 1 : 0;
                        counts["dept_update"] += upsert.LocalDeptId is not null ? 1 : 0;
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        counts["skip"]++;
                        warnings.Add($"部门 {deptOp.Node.Name} 写入失败：{ex.Message}");
                        logs.Add(OrgSyncItemLog.Create(runId, "execute", "upsert",
                            $"{source.Source}|{ExternalTypeDept}|{deptOp.ExternalDeptId}",
                            deptOp.LocalDeptId, deptOp.Node.Name, ex.Message, "fail"));
                    }

                    break;
                }

                case DeptDisableOp disableOp:
                    disableDepts.Add((disableOp.LocalDeptId, disableOp.Name));
                    logs.Add(OrgSyncItemLog.Create(runId, "execute", "disable",
                        $"{source.Source}|{ExternalTypeDept}|{disableOp.LocalDeptId}", disableOp.LocalDeptId,
                        disableOp.Name, "三方部门已删除，本地停用", "ok"));
                    break;

                case UserBatchOp batchOp:
                {
                    var upserts = new List<OrgUserUpsert>(batchOp.Items.Count);
                    var writes = new List<OrgSyncBindingWrite>(batchOp.Items.Count);
                    var refs = new List<OrgSyncUserExternalRef>(batchOp.Items.Count);
                    foreach (var decision in batchOp.Items)
                    {
                        var node = decision.Node;
                        upserts.Add(new OrgUserUpsert(
                            decision.LocalUserId,
                            node.UserName,
                            node.NickName,
                            node.EmployeeNo,
                            node.Email,
                            node.PhoneNumber,
                            node.Gender,
                            node.AvatarUrl,
                            decision.PrimaryDeptId,
                            decision.DeptIds,
                            decision.ManagerLocalId,
                            node.Enabled && !decision.Disable,
                            null));
                        writes.Add(new OrgSyncBindingWrite(ExternalTypeUser, node.ExternalUserId, node.UnionId,
                            decision.LocalUserId ?? 0, OrgSyncFingerprints.OfUser(decision)));
                        refs.Add(new OrgSyncUserExternalRef(node.ExternalUserId, node.UnionId, node.NickName,
                            node.Email, node.AvatarUrl));
                    }

                    try
                    {
                        var results = await mediator.Send(new OrgSyncUserBatchApplyCommand(source.Source,
                            batchOp.Index, upserts, writes, refs), ct);
                        for (var i = 0; i < results.Count; i++)
                        {
                            // 建号失败（UserId=0）不得计为更新，按跳过统计并保留告警
                            if (results[i].UserId == 0)
                            {
                                counts["skip"]++;
                            }
                            else
                            {
                                counts[results[i].Created ? "user_create" : "user_update"]++;
                            }

                            userLocalIds[batchOp.Items[i].Node.ExternalUserId] = results[i].UserId;
                            translationUserIds.Add(results[i].UserId);
                            if (!results[i].Created)
                            {
                                refreshUserIds.Add(results[i].UserId);
                            }

                            foreach (var warning in results[i].Warnings)
                            {
                                warnings.Add($"用户 {batchOp.Items[i].Node.UserName}：{warning}");
                                logs.Add(OrgSyncItemLog.Create(runId, "execute", "upsert",
                                    $"{source.Source}|{ExternalTypeUser}|{batchOp.Items[i].Node.ExternalUserId}",
                                    results[i].UserId, batchOp.Items[i].Node.UserName, warning, "warn"));
                            }
                        }
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        counts["skip"] += batchOp.Items.Count;
                        warnings.Add($"用户批 {batchOp.Index} 写入失败：{ex.Message}");
                        logs.Add(OrgSyncItemLog.Create(runId, "execute", "batch",
                            $"{source.Source}|{ExternalTypeUser}|batch-{batchOp.Index}", null, null, ex.Message, "fail"));
                    }

                    break;
                }

                case UserDisableOp userDisableOp:
                    disableUsers.Add((userDisableOp.LocalUserId, userDisableOp.UserName));
                    logs.Add(OrgSyncItemLog.Create(runId, "execute", "disable",
                        $"{source.Source}|{ExternalTypeUser}|{userDisableOp.LocalUserId}",
                        userDisableOp.LocalUserId, userDisableOp.UserName, "三方用户已删除/离职，本地停用", "ok"));
                    break;
            }
        }

        counts["dept_disable"] = disableDepts.Count;
        counts["user_disable"] = disableUsers.Count;
        if (disableDepts.Count > 0 || disableUsers.Count > 0)
        {
            await mediator.Send(new OrgSyncDisableApplyCommand(disableDepts, disableUsers), ct);
        }

        await FinalizeUserCachesAsync(translationUserIds, refreshUserIds, ct);
        return new ApplyOutcome(counts, warnings, logs);
    }

    /// <summary>
    /// 同步收尾的用户侧缓存与会话收敛：翻译缓存批量失效一次；已有账号刷新权限快照。
    /// 执行端未装配 Identity 时会话端口为空实现，真实刷新发生在 Web 宿主。
    /// </summary>
    private async Task FinalizeUserCachesAsync(IReadOnlyList<long> translationUserIds,
        IReadOnlyList<long> refreshUserIds, CancellationToken ct)
    {
        var distinctTranslationIds = translationUserIds.Distinct().ToArray();
        if (distinctTranslationIds.Length > 0)
        {
            await translationCache.InvalidateAsync(TranslationTypes.UserIdToName, distinctTranslationIds, ct);
            await translationCache.InvalidateAsync(TranslationTypes.UserIdToNickname, distinctTranslationIds, ct);
        }

        foreach (var userId in refreshUserIds.Distinct())
        {
            await sessionManager.RefreshByUserAsync(userId, ct);
        }
    }

    private static string ProviderOf(string source)
        => source.Contains(':') ? source[..source.IndexOf(':')] : source;

    private static string Normalize(string? value) => value?.Trim() ?? string.Empty;

    private static string Serialize(IReadOnlyDictionary<string, int> counts)
        => System.Text.Json.JsonSerializer.Serialize(counts, JsonDefaults.Storage);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "组织同步开始 source={Source} name={DisplayName} trigger={TriggerType} dryRun={DryRun}")]
        public static partial void Started(ILogger logger, string source, string displayName, string triggerType,
            bool dryRun);

        [LoggerMessage(Level = LogLevel.Information, Message = "组织同步演练完成 deptCreate={DeptCreate} userCreate={UserCreate}")]
        public static partial void DryRunDone(ILogger logger, int deptCreate, int userCreate);

        [LoggerMessage(Level = LogLevel.Information, Message = "组织同步完成 runId={RunId} userCreate={UserCreate} userUpdate={UserUpdate}")]
        public static partial void Succeeded(ILogger logger, long runId, int userCreate, int userUpdate);

        [LoggerMessage(Level = LogLevel.Error, Message = "组织同步失败 runId={RunId} error={Error}")]
        public static partial void Failed(ILogger logger, long runId, string error);
    }

    private sealed record ApplyOutcome(IReadOnlyDictionary<string, int> Counts, IReadOnlyList<string> Warnings,
        IReadOnlyList<OrgSyncItemLog> Logs);
}
