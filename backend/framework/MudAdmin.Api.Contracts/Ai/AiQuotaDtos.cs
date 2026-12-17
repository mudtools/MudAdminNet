namespace MudAdmin.Api.Contracts.Ai;

/// <summary>额度主体类型：用户 / 部门 / 角色 / 全局默认</summary>
public enum AiQuotaSubjectType
{
    /// <summary>用户级（直配，永远优先）</summary>
    User,

    /// <summary>部门级（沿部门链就近命中）</summary>
    Dept,

    /// <summary>角色级（多角色按维度取严）</summary>
    Role,

    /// <summary>全局默认（兜底，来源码 global_specific / global_wildcard）</summary>
    Global
}

/// <summary>
/// 额度解析来源档位，供管理端展示「为什么是这个额度」。
/// 对外一律以 <see cref="AiQuotaSources.ToCode"/> 的 snake_case 字符串输出。
/// </summary>
public enum AiQuotaSource
{
    /// <summary>用户级·具体模型</summary>
    UserSpecific,

    /// <summary>用户级·通配</summary>
    UserWildcard,

    /// <summary>部门级·具体模型</summary>
    DeptSpecific,

    /// <summary>部门级·通配</summary>
    DeptWildcard,

    /// <summary>角色级·具体模型</summary>
    RoleSpecific,

    /// <summary>角色级·通配</summary>
    RoleWildcard,

    /// <summary>全局默认·具体模型</summary>
    GlobalSpecific,

    /// <summary>全局默认·通配</summary>
    GlobalWildcard,

    /// <summary>模型级默认（未配置任何额度）</summary>
    ModelDefault
}

/// <summary>来源档位的对外编码与中文说明（唯一映射点，试算与「我的额度」共用）。</summary>
public static class AiQuotaSources
{
    /// <summary>snake_case 来源码（前端契约与展示统一使用）</summary>
    public static string ToCode(AiQuotaSource source) => source switch
    {
        AiQuotaSource.UserSpecific => "user_specific",
        AiQuotaSource.UserWildcard => "user_wildcard",
        AiQuotaSource.DeptSpecific => "dept_specific",
        AiQuotaSource.DeptWildcard => "dept_wildcard",
        AiQuotaSource.RoleSpecific => "role_specific",
        AiQuotaSource.RoleWildcard => "role_wildcard",
        AiQuotaSource.GlobalSpecific => "global_specific",
        AiQuotaSource.GlobalWildcard => "global_wildcard",
        _ => "model_default"
    };

    /// <summary>中文来源名（日志与前端兜底文案）</summary>
    public static string ToDisplayName(AiQuotaSource source) => source switch
    {
        AiQuotaSource.UserSpecific => "用户直配·指定模型",
        AiQuotaSource.UserWildcard => "用户直配·全部模型",
        AiQuotaSource.DeptSpecific => "部门额度·指定模型",
        AiQuotaSource.DeptWildcard => "部门额度·全部模型",
        AiQuotaSource.RoleSpecific => "角色额度·指定模型",
        AiQuotaSource.RoleWildcard => "角色额度·全部模型",
        AiQuotaSource.GlobalSpecific => "全局默认·指定模型",
        AiQuotaSource.GlobalWildcard => "全局默认·全部模型",
        _ => "模型默认"
    };

    /// <summary>来源档位对应的主体类型（用于试算展示主体名称）</summary>
    public static AiQuotaSubjectType ToSubjectType(AiQuotaSource source) => source switch
    {
        AiQuotaSource.UserSpecific or AiQuotaSource.UserWildcard => AiQuotaSubjectType.User,
        AiQuotaSource.DeptSpecific or AiQuotaSource.DeptWildcard => AiQuotaSubjectType.Dept,
        AiQuotaSource.RoleSpecific or AiQuotaSource.RoleWildcard => AiQuotaSubjectType.Role,
        _ => AiQuotaSubjectType.Global
    };
}

/// <summary>解析主体：用户 ID 必填，部门与角色来自会话快照（后台任务可缺省）。</summary>
public sealed record AiQuotaSubject(long UserId, long? DeptId, IReadOnlyCollection<long>? RoleIds);

/// <summary>
/// 一次解析出的额度上限：0 = 不限；<see cref="Source"/> 表示命中的档位。
/// <see cref="Contributors"/> 仅在试算（explain）时填充，日常解析为空集合。
/// </summary>
public sealed record AiQuotaLimit(int CallLimit, int TokenLimit, AiQuotaSource Source)
{
    /// <summary>来源码（snake_case）</summary>
    public string SourceCode => AiQuotaSources.ToCode(Source);

    /// <summary>来源中文名</summary>
    public string SourceName => AiQuotaSources.ToDisplayName(Source);

    /// <summary>全部候选（含未生效的更严来源），试算展示用</summary>
    public IReadOnlyList<AiQuotaContributorVo> Contributors { get; init; } = [];
}

/// <summary>
/// 预扣结果：<see cref="Allowed"/> 为 false 时 <see cref="RejectedDimension"/> 为 call / token，
/// <see cref="RemainingCalls"/> / <see cref="RemainingTokens"/> 为拒绝前剩余（用于生成可操作文案）。
/// </summary>
public sealed record AiQuotaReserveResult(
    bool Allowed,
    string? RejectedDimension,
    int RemainingCalls,
    int RemainingTokens)
{
    /// <summary>允许占用的常量工厂</summary>
    public static AiQuotaReserveResult Ok() => new(true, null, 0, 0);
}

/// <summary>额度绑定分页过滤器</summary>
public sealed record AiQuotaQueryFilter(
    string? Keyword,
    string? SubjectType,
    long? SubjectId,
    long? PolicyId,
    string? ModelKey,
    int PageNum = 1,
    int PageSize = 20);

/// <summary>额度策略分页过滤器</summary>
public sealed record AiQuotaPolicyQueryFilter(
    string? Keyword,
    int PageNum = 1,
    int PageSize = 20);

/// <summary>额度策略业务对象（新增/修改）</summary>
public sealed class AiQuotaPolicyBo
{
    /// <summary>主键（修改必填）</summary>
    public long? Id { get; set; }

    /// <summary>策略名称（全局唯一）</summary>
    public string? Name { get; set; }

    /// <summary>每日调用次数上限（0 = 不限）</summary>
    public int DailyCallLimit { get; set; }

    /// <summary>每日 token 上限（0 = 不限）</summary>
    public int DailyTokenLimit { get; set; }

    /// <summary>备注</summary>
    public string? Remark { get; set; }
}

/// <summary>额度策略视图（管理端列表/详情）</summary>
public sealed class AiQuotaPolicyVo
{
    /// <summary>主键</summary>
    public long Id { get; set; }

    /// <summary>策略名称</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>每日调用次数上限（0 = 不限）</summary>
    public int DailyCallLimit { get; set; }

    /// <summary>每日 token 上限（0 = 不限）</summary>
    public int DailyTokenLimit { get; set; }

    /// <summary>备注</summary>
    public string? Remark { get; set; }

    /// <summary>被多少个绑定引用（删除保护展示）</summary>
    public int BoundCount { get; set; }

    /// <summary>更新时间</summary>
    public DateTime? UpdateTime { get; set; }
}

/// <summary>额度策略下拉项（绑定表单用）</summary>
public sealed record AiQuotaPolicyOptionVo(long Id, string Name, int DailyCallLimit, int DailyTokenLimit);

/// <summary>额度绑定业务对象（新增）</summary>
public sealed class AiQuotaAssignmentBo
{
    /// <summary>策略主键</summary>
    public long? PolicyId { get; set; }

    /// <summary>主体类型（User / Dept / Role / Global）</summary>
    public string? SubjectType { get; set; }

    /// <summary>主体 ID（Global 固定 0）</summary>
    public long SubjectId { get; set; }

    /// <summary>模型标识；null/空 = 全部模型通配</summary>
    public string? ModelKey { get; set; }
}

/// <summary>批量绑定业务对象（多主体一次下发）</summary>
public sealed class AiQuotaAssignmentBatchBo
{
    /// <summary>策略主键</summary>
    public long? PolicyId { get; set; }

    /// <summary>主体类型（User / Dept / Role；全局默认不支持批量）</summary>
    public string? SubjectType { get; set; }

    /// <summary>主体 ID 列表</summary>
    public IReadOnlyList<long>? SubjectIds { get; set; }

    /// <summary>模型标识；null/空 = 全部模型通配</summary>
    public string? ModelKey { get; set; }

    /// <summary>冲突策略：skip（跳过，默认）/ overwrite（覆盖为所选策略）</summary>
    public string? OnConflict { get; set; }
}

/// <summary>额度绑定修改业务对象：主体与模型参与唯一索引，只允许换策略</summary>
public sealed class AiQuotaAssignmentUpdateBo
{
    /// <summary>绑定主键</summary>
    public long Id { get; set; }

    /// <summary>新策略主键</summary>
    public long? PolicyId { get; set; }
}

/// <summary>额度绑定视图（管理端列表/详情）</summary>
public sealed class AiQuotaAssignmentVo
{
    /// <summary>绑定主键</summary>
    public long Id { get; set; }

    /// <summary>策略主键</summary>
    public long PolicyId { get; set; }

    /// <summary>策略名称</summary>
    public string PolicyName { get; set; } = string.Empty;

    /// <summary>主体类型（User / Dept / Role / Global）</summary>
    public string SubjectType { get; set; } = string.Empty;

    /// <summary>主体 ID</summary>
    public long SubjectId { get; set; }

    /// <summary>主体名称（Global 返回 null，由前端渲染「全局默认」）</summary>
    public string? SubjectName { get; set; }

    /// <summary>主体编码（仅用户账号）</summary>
    public string? SubjectCode { get; set; }

    /// <summary>主体所属分组（仅用户所属部门名）</summary>
    public string? SubjectGroupName { get; set; }

    /// <summary>主体是否仍然存在且启用（失效绑定标黄并可批量清理）</summary>
    public bool SubjectActive { get; set; }

    /// <summary>覆盖人数（部门=子树启用用户数、角色=成员数；用户/全局为 null）</summary>
    public int? CoveredUserCount { get; set; }

    /// <summary>模型标识；空串 = 全部模型通配</summary>
    public string ModelKey { get; set; } = string.Empty;

    /// <summary>每日调用次数上限（0 = 不限）</summary>
    public int DailyCallLimit { get; set; }

    /// <summary>每日 token 上限（0 = 不限）</summary>
    public int DailyTokenLimit { get; set; }

    /// <summary>策略备注</summary>
    public string? Remark { get; set; }

    /// <summary>更新时间</summary>
    public DateTime? UpdateTime { get; set; }
}

/// <summary>批量绑定结果计数</summary>
public sealed record AiQuotaBatchResultVo(int Created, int Skipped, int Overwritten);

/// <summary>试算候选来源（含未生效的候选，便于解释「为什么不是它」）</summary>
public sealed class AiQuotaContributorVo
{
    /// <summary>来源码（snake_case）</summary>
    public string Source { get; set; } = string.Empty;

    /// <summary>来源中文名</summary>
    public string SourceName { get; set; } = string.Empty;

    /// <summary>主体类型（User / Dept / Role / Global）</summary>
    public string SubjectType { get; set; } = string.Empty;

    /// <summary>主体 ID（模型默认为 0）</summary>
    public long SubjectId { get; set; }

    /// <summary>主体名称（试算侧回填；模型默认为模型标识）</summary>
    public string? SubjectName { get; set; }

    /// <summary>候选的次数上限（0 = 不限）</summary>
    public int CallLimit { get; set; }

    /// <summary>候选的 token 上限（0 = 不限）</summary>
    public int TokenLimit { get; set; }

    /// <summary>次数维度是否最终生效</summary>
    public bool AppliedCall { get; set; }

    /// <summary>token 维度是否最终生效</summary>
    public bool AppliedToken { get; set; }
}

/// <summary>额度试算结果（GET /ai/quota/effective）</summary>
public sealed class AiQuotaEffectiveVo
{
    /// <summary>被试算的用户</summary>
    public long UserId { get; set; }

    /// <summary>模型标识</summary>
    public string ModelKey { get; set; } = string.Empty;

    /// <summary>生效次数上限（0 = 不限）</summary>
    public int CallLimit { get; set; }

    /// <summary>生效 token 上限（0 = 不限）</summary>
    public int TokenLimit { get; set; }

    /// <summary>来源码（snake_case）</summary>
    public string Source { get; set; } = string.Empty;

    /// <summary>来源中文名</summary>
    public string SourceName { get; set; } = string.Empty;

    /// <summary>全部候选来源（按生效情况标记）</summary>
    public IReadOnlyList<AiQuotaContributorVo> Contributors { get; set; } = [];
}

/// <summary>当前用户的生效额度（业务端「我的额度」）</summary>
public sealed record AiMyQuotaVo(
    string? ModelKey,
    int CallLimit,
    int TokenLimit,
    int UsedCalls,
    int UsedTokens,
    int RemainingCalls,
    int RemainingTokens,
    string Source,
    string SourceName);

/// <summary>
/// 额度绑定读取投影（绑定 ⋈ 策略）：解析器快照与管理端列表共用同一份结构，避免两处口径漂移。
/// </summary>
public sealed record AiQuotaEntry(
    long Id,
    long PolicyId,
    string PolicyName,
    int DailyCallLimit,
    int DailyTokenLimit,
    string? Remark,
    string SubjectType,
    long SubjectId,
    string ModelKey,
    DateTime? UpdateTime);
