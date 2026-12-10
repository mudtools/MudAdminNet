namespace MudAdmin.Api.Contracts.Ai;

/// <summary>
/// 压缩记录来源：<paramref name="Trigger"/> = 达 token 阈值主动压缩；
/// <paramref name="Passive"/> = 未达阈值但因字符预算被动裁剪（只记一次）。
/// </summary>
public static class AiCompactionSources
{
    public const string Trigger = "trigger";
    public const string Passive = "passive";

    public static bool IsValid(string? value) => value is Trigger or Passive;
}

/// <summary>
/// 会话压缩记录视图（<c>sys_ai_chat_compaction</c>）：供会话「详情」抽屉展示。
/// </summary>
public sealed record AiChatCompactionItem(
    long Id,
    string SessionId,
    string? ModelKey,
    long? AgentId,
    long? AgentVersionId,
    long ThroughSeq,
    string Summary,
    int DroppedTurns,
    string Source,
    DateTime CreatedTime);

/// <summary>
/// 模型模板预设视图（<c>sys_ai_provider_model_preset</c>）：模型页「从模板快速填充」的后端唯一真源。
/// </summary>
public sealed record AiProviderModelPresetVo(
    string Provider,
    string ModelType,
    string ModelName,
    int? Dimension,
    bool SupportsTools,
    string? BaseUrl,
    string? DocsUrl,
    int Sort);

/// <summary>
/// 技能包状态：启用 / 停用。
/// </summary>
public static class AiSkillPackageStatuses
{
    public const string Enabled = "0";
    public const string Disabled = "1";
}

/// <summary>
/// 文件型技能包视图（<c>sys_ai_skill_package</c>）；ZIP 字节只存 OSS 引用，正文入表。
/// </summary>
public sealed record AiSkillPackageVo(
    long Id,
    string Name,
    int Version,
    string Description,
    string Status,
    IReadOnlyList<string> Resources,
    DateTime CreateTime,
    DateTime? UpdateTime);

/// <summary>
/// 技能包上传结果。
/// </summary>
public sealed record AiSkillUploadResult(long Id, string Name, string Message);

/// <summary>
/// 运行时技能包（已启用且版本与发布快照冻结值一致）；<see cref="Content"/> 是 SKILL.md 正文（不可信内容）。
/// </summary>
public sealed record AiPublishedSkillPackage(
    long Id,
    string Name,
    int Version,
    string Description,
    string Content,
    IReadOnlyList<AiSkillResourceSummary> Resources);

/// <summary>技能包资源清单条目（运行期只读；不注入全文）。</summary>
public sealed record AiSkillResourceSummary(string Path, long Bytes, string? Summary = null);

/// <summary>
/// 发布快照冻结的技能包引用：技能包 ID + 绑定时刻的版本。
/// 运行期按此读取正文，技能包升版后旧快照不再命中（不静默换新版）。
/// </summary>
public sealed record AiSkillPackageRef(long SkillPackageId, int Version);

/// <summary>
/// 技能包运行时目录：按 ID 批量读取已启用的技能包正文，供工具目录注册 <c>skill_{name}</c> 工具。
/// 实现位于 Persistence.FreeSql；对话链路与目录共用，避免两处拼口径。
/// </summary>
public interface IAiSkillPackageCatalog
{
    /// <summary>全部启用技能包（管理端列表/目录展示用）。</summary>
    Task<IReadOnlyList<AiPublishedSkillPackage>> ListEnabledAsync(CancellationToken ct = default);

    /// <summary>按 ID 批量读取启用技能包；不存在或已停用的 ID 直接缺席。</summary>
    Task<IReadOnlyList<AiPublishedSkillPackage>> ListEnabledByIdsAsync(IReadOnlyCollection<long> ids,
        CancellationToken ct = default);

    /// <summary>
    /// 按「ID + 发布冻结版本」批量读取启用技能包（PRD-23 §3.5）：
    /// 版本与当前版本不一致（技能包升版）或已停用的引用直接缺席，不静默换成新版正文。
    /// </summary>
    Task<IReadOnlyList<AiPublishedSkillPackage>> ListEnabledByRefsAsync(
        IReadOnlyCollection<AiSkillPackageRef> refs, CancellationToken ct = default);
}

/// <summary>
/// 子智能体调用结果（父子归因与耗时/token 展示）。
/// </summary>
public sealed record AiSubAgentInvocation(
    long SubAgentId,
    string SubAgentName,
    string ResultText,
    int InputTokens,
    int OutputTokens,
    int DurationMs,
    int Depth);
