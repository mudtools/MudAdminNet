namespace MudAdmin.Api.Contracts.Ai;

/// <summary>额度目标类型（用户 / 部门）</summary>
public enum AiQuotaTargetType
{
    /// <summary>用户级</summary>
    User,

    /// <summary>部门级</summary>
    Dept
}

/// <summary>
/// 额度解析来源，供管理端展示「为什么是这个额度」：
/// 用户具体 / 用户通配 / 部门具体 / 部门通配 / 模型默认。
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

    /// <summary>模型级默认</summary>
    ModelDefault
}

/// <summary>
/// 一次解析出的额度上限：0 = 不限；<see cref="Source"/> 表示命中档位。
/// </summary>
public sealed record AiQuotaLimit(int CallLimit, int TokenLimit, AiQuotaSource Source);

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

/// <summary>额度配置查询过滤器</summary>
public sealed record AiQuotaQueryFilter(
    string? TargetType,
    long? TargetId,
    string? Keyword,
    int PageNum = 1,
    int PageSize = 20);

/// <summary>额度配置业务对象（新增/修改）</summary>
public sealed class AiQuotaBo
{
    /// <summary>主键（修改必填）</summary>
    public long? Id { get; set; }

    /// <summary>目标类型（User / Dept）</summary>
    public string? TargetType { get; set; }

    /// <summary>目标 ID（用户或部门）</summary>
    public long? TargetId { get; set; }

    /// <summary>模型标识；null/空 = 全部模型通配</summary>
    public string? ModelKey { get; set; }

    /// <summary>每日调用次数上限（0 = 不限）</summary>
    public int DailyCallLimit { get; set; }

    /// <summary>每日 token 上限（0 = 不限）</summary>
    public int DailyTokenLimit { get; set; }

    /// <summary>备注</summary>
    public string? Remark { get; set; }
}

/// <summary>额度配置视图（管理端列表/详情）</summary>
public sealed class AiQuotaVo
{
    /// <summary>主键</summary>
    public long Id { get; set; }

    /// <summary>目标类型（User / Dept）</summary>
    public string? TargetType { get; set; }

    /// <summary>目标 ID</summary>
    public long TargetId { get; set; }

    /// <summary>目标名称（用户昵称或部门名称，由查询侧按目标类型回填）</summary>
    public string? TargetName { get; set; }

    /// <summary>目标账号（仅用户目标；部门目标为空）</summary>
    public string? TargetCode { get; set; }

    /// <summary>用户所属部门名称（仅用户目标，用于解释「为什么命中这条部门额度」）</summary>
    public string? TargetDeptName { get; set; }

    /// <summary>覆盖人数（仅部门目标：本部门及下级部门的启用用户数，辅助决策）</summary>
    public int CoveredUserCount { get; set; }

    /// <summary>模型标识；空串 = 全部模型通配</summary>
    public string? ModelKey { get; set; }

    /// <summary>每日调用次数上限（0 = 不限）</summary>
    public int DailyCallLimit { get; set; }

    /// <summary>每日 token 上限（0 = 不限）</summary>
    public int DailyTokenLimit { get; set; }

    /// <summary>备注</summary>
    public string? Remark { get; set; }

    /// <summary>创建时间</summary>
    public DateTime? CreateTime { get; set; }

    /// <summary>更新时间</summary>
    public DateTime? UpdateTime { get; set; }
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
    AiQuotaSource Source);

/// <summary>
/// 额度表读取投影（Persistence 实现 <c>IAiQuotaStore</c> 返回，不含翻译字段）。
/// </summary>
public sealed record AiQuotaRecord(
    long Id,
    string TargetType,
    long TargetId,
    string ModelKey,
    int DailyCallLimit,
    int DailyTokenLimit,
    string? Remark,
    DateTime? CreateTime,
    DateTime? UpdateTime);
