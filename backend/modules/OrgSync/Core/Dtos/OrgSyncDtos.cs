using MudAdmin.Modules.OrgSync.Application.Ports;

namespace MudAdmin.Modules.OrgSync.Dtos;

/// <summary>单个用户的账号决策（AccountPolicy 产出，Planner 消费）。</summary>
public sealed record OrgUserDecision(
    OrgUserNode Node,
    long? LocalUserId,
    long PrimaryDeptId,
    IReadOnlyList<long> DeptIds,
    long? ManagerLocalId,
    bool Exists,
    bool Skip,
    /// <summary>三方已删除/离职：执行侧应停用（不物理删除）</summary>
    bool Disable,
    IReadOnlyList<string> Warnings);

/// <summary>同步源业务对象（新增/修改，凭据只允许经部署注入）。</summary>
public sealed record OrgSyncSourceBo(
    long? Id,
    string Source,
    string KeyName,
    string DisplayName,
    string AppId,
    string AppSecret,
    bool Enabled,
    bool SyncDepts,
    bool SyncUsers,
    string? ScopeConfig);

/// <summary>同步源视图对象（不下发凭据）。</summary>
public sealed record OrgSyncSourceVo(
    long Id,
    string Source,
    string KeyName,
    string DisplayName,
    bool Enabled,
    bool SyncDepts,
    bool SyncUsers,
    string? ScopeConfig,
    DateTime? CreateTime,
    DateTime? UpdateTime);

/// <summary>手动触发入参（trigger_type=manual；dry_run 缺省取配置）。</summary>
public sealed record OrgSyncTriggerBo(long SourceId, string? TriggerType = null, bool? DryRun = null);

/// <summary>同步范围更新入参（不含凭据）。</summary>
public sealed record OrgSyncScopeBo(bool SyncDepts, bool SyncUsers, string? ScopeConfig);

/// <summary>运行记录视图对象。</summary>
public sealed record OrgSyncRunVo(
    long Id,
    long SourceId,
    string TriggerType,
    bool DryRun,
    string Status,
    DateTime? StartedAt,
    DateTime? FinishedAt,
    string? TotalCountsJson,
    string? ResultCountsJson,
    string? ErrorMessage);

/// <summary>明细日志视图对象。</summary>
public sealed record OrgSyncItemLogVo(
    long Id,
    long RunId,
    string Phase,
    string Action,
    string ObjectKey,
    long? SubjectId,
    string? SubjectName,
    string Message,
    string Result);

/// <summary>绑定关系视图对象。</summary>
public sealed record OrgSyncBindingVo(
    long Id,
    string Source,
    string ExternalType,
    string ExternalId,
    string? UnionId,
    long LocalId,
    string BindStatus,
    DateTime? LastSyncTime);

/// <summary>同步运行结果（演练或实跑共用）。</summary>
public sealed record OrgSyncRunResult(
    long? RunId,
    bool DryRun,
    IReadOnlyDictionary<string, int> Counts,
    IReadOnlyList<string> Warnings);
