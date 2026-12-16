using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Domain.System;

/// <summary>
/// AI 额度策略（sys_ai_quota_policy）：可被多个「主体 × 模型」绑定共享的纯数值模板。
/// <para>
/// 只承载数值，不携带模型：模型归属由 <see cref="SysAiQuotaAssignment"/> 持有，
/// 这样同一组数值可复用到任意主体与模型，改值一次即对全部绑定生效。
/// 0 = 不限（单维）；两维不得同时为 0（等于无需配置）。
/// </para>
/// </summary>
public class SysAiQuotaPolicy : AuditableEntity, IAggregateRoot
{
    /// <summary>策略名称最大长度</summary>
    public const int MaxNameLength = 64;

    /// <summary>备注最大长度</summary>
    public const int MaxRemarkLength = 500;

    /// <summary>主键（应用侧雪花）</summary>
    public long Id { get; set; }

    /// <summary>策略名称（全局唯一）</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>每日调用次数上限（0 = 不限）</summary>
    public int DailyCallLimit { get; set; }

    /// <summary>每日 token 上限（0 = 不限）</summary>
    public int DailyTokenLimit { get; set; }

    /// <summary>备注</summary>
    public string? Remark { get; set; }

    /// <summary>是否配置了任一维度上限</summary>
    public bool HasAnyLimit => DailyCallLimit > 0 || DailyTokenLimit > 0;

    /// <summary>新增策略（名称唯一性由用例层校验）</summary>
    public static SysAiQuotaPolicy Create(string? name, int dailyCallLimit, int dailyTokenLimit, string? remark)
    {
        var policy = new SysAiQuotaPolicy();
        policy.Update(name, dailyCallLimit, dailyTokenLimit, remark);
        return policy;
    }

    /// <summary>修改策略数值（名称变更时用例层重跑唯一性校验）</summary>
    public void Update(string? name, int dailyCallLimit, int dailyTokenLimit, string? remark)
    {
        var trimmedName = name?.Trim();
        if (string.IsNullOrEmpty(trimmedName))
        {
            throw new DomainException("策略名称不能为空");
        }

        if (trimmedName.Length > MaxNameLength)
        {
            throw new DomainException($"策略名称不能超过 {MaxNameLength} 个字符");
        }

        var callLimit = Math.Clamp(dailyCallLimit, 0, SysAiModel.MaxDailyCallLimit);
        var tokenLimit = Math.Clamp(dailyTokenLimit, 0, SysAiModel.MaxDailyTokenLimit);
        if (callLimit == 0 && tokenLimit == 0)
        {
            throw new DomainException("每日次数与 token 上限不能同时为 0");
        }

        Name = trimmedName;
        DailyCallLimit = callLimit;
        DailyTokenLimit = tokenLimit;
        Remark = TrimRemark(remark);
    }

    private static string? TrimRemark(string? remark)
    {
        if (string.IsNullOrWhiteSpace(remark))
        {
            return null;
        }

        var trimmed = remark.Trim();
        return trimmed.Length > MaxRemarkLength ? trimmed[..MaxRemarkLength] : trimmed;
    }
}
