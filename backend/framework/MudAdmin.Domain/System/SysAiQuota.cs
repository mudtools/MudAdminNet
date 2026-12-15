using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Domain.System;

/// <summary>
/// AI 用量额度配置（sys_ai_quota）：在「目标（用户/部门）× 模型（具体/通配）」上声明每日调用次数与 token 双上限。
/// <para>
/// 解析优先级：用户级（具体→通配）&gt; 部门链就近（具体→通配）&gt; 模型级默认。0 = 不限；两个维度至少一个 &gt; 0。
/// <c>ModelKey</c> 为空串表示该目标的全部模型通配（不用 null，规避数据库 NULL 唯一索引歧义）。
/// </para>
/// </summary>
public class SysAiQuota : LogicalDeleteEntity, IAggregateRoot
{
    /// <summary>用户目标类型标识</summary>
    public const string UserTargetType = "User";

    /// <summary>部门目标类型标识</summary>
    public const string DeptTargetType = "Dept";

    /// <summary>目标类型最大长度</summary>
    public const int MaxTargetTypeLength = 16;

    /// <summary>模型标识最大长度（与 <see cref="SysAiModel.MaxModelKeyLength"/> 对齐）</summary>
    public const int MaxModelKeyLength = SysAiModel.MaxModelKeyLength;

    /// <summary>备注最大长度</summary>
    public const int MaxRemarkLength = 500;

    /// <summary>通配模型的存储值（空串）</summary>
    public const string WildcardModelKey = "";

    public static readonly string[] TargetTypes = [UserTargetType, DeptTargetType];

    /// <summary>主键（应用侧雪花）</summary>
    public long Id { get; set; }

    /// <summary>目标类型（User / Dept）</summary>
    public string TargetType { get; set; } = UserTargetType;

    /// <summary>目标 ID（用户 ID 或部门 ID）</summary>
    public long TargetId { get; set; }

    /// <summary>模型标识；空串 = 该目标全部模型通配</summary>
    public string ModelKey { get; set; } = WildcardModelKey;

    /// <summary>每日调用次数上限（0 = 不限）</summary>
    public int DailyCallLimit { get; set; }

    /// <summary>每日 token 上限（0 = 不限）</summary>
    public int DailyTokenLimit { get; set; }

    /// <summary>备注</summary>
    public string? Remark { get; set; }

    /// <summary>是否配置了任一维度上限</summary>
    public bool HasAnyLimit => DailyCallLimit > 0 || DailyTokenLimit > 0;

    /// <summary>是否全部模型通配</summary>
    public bool IsWildcard => string.IsNullOrWhiteSpace(ModelKey);

    /// <summary>新增额度配置（目标存在性与模型合法性由用例层校验）</summary>
    public static SysAiQuota Create(string? targetType, long targetId, string? modelKey, int dailyCallLimit,
        int dailyTokenLimit, string? remark)
    {
        var type = NormalizeTargetType(targetType);
        if (targetId <= 0)
        {
            throw new DomainException("额度目标 ID 必须大于 0");
        }

        var key = NormalizeModelKey(modelKey);
        if (key.Length > MaxModelKeyLength)
        {
            throw new DomainException($"模型标识不能超过 {MaxModelKeyLength} 个字符");
        }

        var callLimit = Clamp(dailyCallLimit, SysAiModel.MaxDailyCallLimit);
        var tokenLimit = Clamp(dailyTokenLimit, SysAiModel.MaxDailyTokenLimit);
        if (callLimit == 0 && tokenLimit == 0)
        {
            throw new DomainException("每日次数上限与 token 上限不能同时为 0（等于不限，无需配置）");
        }

        return new SysAiQuota
        {
            TargetType = type,
            TargetId = targetId,
            ModelKey = key,
            DailyCallLimit = callLimit,
            DailyTokenLimit = tokenLimit,
            Remark = TrimToNull(remark)
        };
    }

    /// <summary>修改额度配置（目标或模型变更时按新组合校验唯一性）</summary>
    public void Update(string? targetType, long targetId, string? modelKey, int dailyCallLimit,
        int dailyTokenLimit, string? remark)
    {
        var type = NormalizeTargetType(targetType);
        if (targetId <= 0)
        {
            throw new DomainException("额度目标 ID 必须大于 0");
        }

        TargetType = type;
        TargetId = targetId;
        ModelKey = NormalizeModelKey(modelKey);
        DailyCallLimit = Clamp(dailyCallLimit, SysAiModel.MaxDailyCallLimit);
        DailyTokenLimit = Clamp(dailyTokenLimit, SysAiModel.MaxDailyTokenLimit);
        if (!HasAnyLimit)
        {
            throw new DomainException("每日次数上限与 token 上限不能同时为 0（等于不限，无需配置）");
        }
        Remark = TrimToNull(remark);
    }

    /// <summary>目标类型归一：仅支持 User / Dept</summary>
    public static string NormalizeTargetType(string? targetType)
    {
        var value = targetType?.Trim();
        if (value is UserTargetType or DeptTargetType)
        {
            return value;
        }
        throw new DomainException("额度目标类型仅支持 User 或 Dept");
    }

    /// <summary>模型标识归一：null/空白 → 通配空串；非法字符拒绝（与模型标识同一口径）</summary>
    public static string NormalizeModelKey(string? modelKey)
    {
        var trimmed = TrimToNull(modelKey);
        return trimmed is null ? WildcardModelKey : trimmed;
    }

    private static int Clamp(int value, int max) => Math.Clamp(value, 0, max);

    private static string? TrimToNull(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }
        var trimmed = value.Trim();
        return trimmed.Length > MaxRemarkLength ? trimmed[..MaxRemarkLength] : trimmed;
    }
}
