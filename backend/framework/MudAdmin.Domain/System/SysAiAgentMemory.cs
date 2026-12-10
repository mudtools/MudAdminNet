using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Domain.System;

/// <summary>
/// 智能体长期记忆（sys_ai_agent_memory；docs/PRD/AI能力完善方案.md FR-1）：
/// 按「用户 + 智能体（可空）」隔离，记录用户偏好、稳定事实与任务约束，供对话前语义召回。
/// <para>
/// 不变量：归属用户必填；类型只允许 preference/fact/task/other/short_term/feedback 且创建后不可改；
/// 正文 ≤ 2000 字符、关键词 ≤ 200 字符、重要度 0–10；short_term 必须带 1 小时–7 天的过期时间。
/// 向量由服务端写入（JSON 浮点数组），
/// 嵌入为空时召回退化为关键词匹配；过期后立即退出召回，并由 <c>aiAgentMemoryClean</c> 任务分批物理删除。
/// </para>
/// </summary>
public sealed class SysAiAgentMemory : ConcurrencyEntity, IAggregateRoot
{
    /// <summary>正文字符上限</summary>
    public const int MaxContentChars = 2_000;

    /// <summary>关键词字符上限</summary>
    public const int MaxKeywordsLength = 200;

    /// <summary>重要度上限</summary>
    public const int MaxImportance = 10;

    /// <summary>默认重要度</summary>
    public const int DefaultImportance = 5;

    /// <summary>短期记忆最短留存（低于此时长视为无效的一次性事实）</summary>
    public static readonly TimeSpan ShortTermMinLifetime = TimeSpan.FromHours(1);

    /// <summary>短期记忆最长留存</summary>
    public static readonly TimeSpan ShortTermMaxLifetime = TimeSpan.FromDays(7);

    /// <summary>主键（应用侧雪花；插入时由 AOP 自动填充）</summary>
    public long Id { get; set; }

    /// <summary>归属用户（所有查询强制过滤）</summary>
    public long UserId { get; set; }

    /// <summary>关联智能体（可空 = 全局记忆，对所有智能体生效）</summary>
    public long? AgentId { get; set; }

    /// <summary>记忆类型（见 <see cref="AiMemoryTypes"/>）</summary>
    public string MemoryType { get; set; } = AiMemoryTypes.Other;

    /// <summary>记忆正文</summary>
    public string Content { get; set; } = string.Empty;

    /// <summary>检索关键词（逗号/空格分隔，用于关键词通道与近似去重）</summary>
    public string? Keywords { get; set; }

    /// <summary>重要度（0–10，召回排序加权项）</summary>
    public int Importance { get; set; } = DefaultImportance;

    /// <summary>向量（JSON 浮点数组；无 Embedding 模型时为空）</summary>
    public string? Embedding { get; set; }

    /// <summary>过期时间（UTC，可空 = 长期有效；short_term 必填）</summary>
    public DateTime? ExpireTime { get; set; }

    /// <summary>命中次数（召回被采纳时累加，用于热度排序）</summary>
    public int HitCount { get; set; }

    /// <summary>最近命中时间（UTC，可空 = 从未命中）</summary>
    public DateTime? LastHitTime { get; set; }

    /// <summary>状态（0 正常 / 1 停用）</summary>
    public string Status { get; set; } = SystemConstants.Normal;

    /// <summary>是否启用</summary>
    public bool IsEnabled => Status == SystemConstants.Normal;

    /// <summary>是否已过期</summary>
    public bool IsExpired(DateTime nowUtc) => ExpireTime is { } expire && expire <= nowUtc;

    /// <summary>创建记忆：校验归属、类型、正文长度、重要度与短期记忆过期时间。</summary>
    public static SysAiAgentMemory Create(long userId, long? agentId, string? memoryType, string? content,
        string? keywords, int? importance, DateTime? expireTime, DateTime nowUtc)
    {
        if (userId <= 0)
        {
            throw new DomainException("记忆归属用户不能为空");
        }
        if (agentId is <= 0)
        {
            throw new DomainException("关联智能体标识不合法");
        }

        var type = NormalizeType(memoryType);
        ValidateExpireTime(type, expireTime, nowUtc);
        return new SysAiAgentMemory
        {
            UserId = userId,
            AgentId = agentId,
            MemoryType = type,
            Content = NormalizeContent(content),
            Keywords = NormalizeKeywords(keywords),
            Importance = NormalizeImportance(importance),
            ExpireTime = expireTime
        };
    }

    /// <summary>
    /// 更正记忆：类型不可改；<paramref name="keywords"/> 传 null 表示保持不变（空串表示清空）。
    /// </summary>
    public void UpdateDetails(string? content, string? keywords, int? importance, DateTime? expireTime,
        DateTime nowUtc, bool updateExpireTime = true)
    {
        Content = NormalizeContent(content);
        if (keywords is not null)
        {
            Keywords = NormalizeKeywords(keywords);
        }
        Importance = NormalizeImportance(importance);
        if (updateExpireTime)
        {
            ValidateExpireTime(MemoryType, expireTime, nowUtc);
            ExpireTime = expireTime;
        }
    }

    /// <summary>记录一次召回命中（异步旁路调用，失败不影响召回结果）。</summary>
    public void RecordHit(DateTime nowUtc)
    {
        HitCount++;
        LastHitTime = nowUtc;
    }

    /// <summary>
    /// 过期时间校验：仅 short_term 强制要求，且时长落在 [1 小时, 7 天]；
    /// 其余类型允许空（长期有效），也允许显式传值用于提前失效。
    /// </summary>
    public static void ValidateExpireTime(string memoryType, DateTime? expireTime, DateTime nowUtc)
    {
        if (!string.Equals(memoryType, AiMemoryTypes.ShortTerm, StringComparison.Ordinal))
        {
            return;
        }
        if (expireTime is not { } expire)
        {
            throw new DomainException("短期记忆必须设置过期时间（1 小时–7 天）");
        }

        var lifetime = expire.ToUniversalTime() - nowUtc;
        if (lifetime < ShortTermMinLifetime || lifetime > ShortTermMaxLifetime)
        {
            throw new DomainException("短期记忆的过期时间需在 1 小时至 7 天之间");
        }
    }

    /// <summary>写入向量（空值表示清除）</summary>
    public void SetEmbedding(string? embedding) => Embedding = embedding;

    /// <summary>停用/启用（保留审计痕迹，不物理删除）</summary>
    public void ChangeStatus(string? status)
        => Status = string.Equals(status?.Trim(), SystemConstants.Disable, StringComparison.Ordinal)
            ? SystemConstants.Disable
            : SystemConstants.Normal;

    /// <summary>规范化类型（空/非法直接拒绝，避免脏数据进入召回排序）</summary>
    public static string NormalizeType(string? memoryType)
    {
        var value = memoryType?.Trim().ToLowerInvariant();
        return AiMemoryTypes.IsValid(value)
            ? value!
            : throw new DomainException("记忆类型仅支持 preference、fact、task、other、short_term、feedback");
    }

    /// <summary>规范化正文：去首尾空白，拒绝空与超长</summary>
    public static string NormalizeContent(string? content)
    {
        var value = content?.Trim() ?? string.Empty;
        if (value.Length == 0)
        {
            throw new DomainException("记忆内容不能为空");
        }
        return value.Length <= MaxContentChars
            ? value
            : throw new DomainException($"记忆内容不能超过 {MaxContentChars} 个字符");
    }

    /// <summary>
    /// 规范化关键词：以「, ， ; ； 、 空白」切分 → 去空 → 忽略大小写去重（保留首次大小写）→ 排序 → ", " 拼接；
    /// 空集合归一为 null；对归一后结果做长度校验。
    /// 归一后为稳定串，使 <c>FindDuplicateAsync</c> 的精确比较实现"顺序无关、分隔符无关"的近似去重。
    /// </summary>
    public static string? NormalizeKeywords(string? keywords)
    {
        if (string.IsNullOrWhiteSpace(keywords))
        {
            return null;
        }

        var tokens = keywords
            .Split(KeywordSeparators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(token => token.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(token => token, StringComparer.Ordinal)
            .ToList();
        if (tokens.Count == 0)
        {
            return null;
        }

        var normalized = string.Join(", ", tokens);
        return normalized.Length <= MaxKeywordsLength
            ? normalized
            : throw new DomainException($"记忆关键词不能超过 {MaxKeywordsLength} 个字符");
    }

    private static readonly char[] KeywordSeparators = [',', '，', ';', '；', '、', ' ', '\t', '\r', '\n'];

    /// <summary>规范化重要度：缺省 5，范围 0–10</summary>
    public static int NormalizeImportance(int? importance)
        => importance is { } value
            ? Math.Clamp(value, 0, MaxImportance)
            : DefaultImportance;
}

/// <summary>记忆类型稳定码（与 <c>MudAdmin.Api.Contracts.Ai.AiMemoryTypes</c> 保持一致；Domain 不引用 Contracts，故在此重复定义）。</summary>
public static class AiMemoryTypes
{
    public const string Preference = "preference";
    public const string Fact = "fact";
    public const string Task = "task";
    public const string Other = "other";

    /// <summary>短期记忆（一次性事实；写入必须带过期时间，1 小时–7 天）</summary>
    public const string ShortTerm = "short_term";

    /// <summary>用户指正（可被 delete_memory 优先清理）</summary>
    public const string Feedback = "feedback";

    public static bool IsValid(string? value)
        => value is Preference or Fact or Task or Other or ShortTerm or Feedback;
}
