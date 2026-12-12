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
/// 文件型技能包视图（<c>sys_ai_skill_package</c> 版本行）；ZIP 字节只存 OSS 引用，正文入表。
/// <see cref="Content"/> / <see cref="ResourceDetails"/> 仅详情场景填充，列表场景为 null。
/// </summary>
public sealed record AiSkillPackageVo(
    long Id,
    string Name,
    int Version,
    string Description,
    string Status,
    IReadOnlyList<string> Resources,
    DateTime CreateTime,
    DateTime? UpdateTime,
    string Sha256,
    long SizeBytes,
    /// <summary>同名版本总数（列表聚合展示；详情场景为 1）</summary>
    int VersionCount = 1,
    string? Remark = null,
    string? Content = null,
    IReadOnlyList<AiSkillResourceSummary>? ResourceDetails = null);

/// <summary>
/// 技能包上传结果：<see cref="Created"/> = false 表示内容与既有版本一致（幂等命中，未新建版本行）。
/// </summary>
public sealed record AiSkillUploadResult(long Id, string Name, int Version, bool Created, string Message);

/// <summary>
/// 运行时技能包（已启用）；<see cref="Content"/> 是 SKILL.md 正文（不可信内容）。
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

/// <summary>版本历史条目（同一技能名下的单个版本行）。</summary>
public sealed record AiSkillVersionVo(
    long Id,
    int Version,
    string Status,
    long SizeBytes,
    string Sha256,
    string? Remark,
    DateTime CreateTime,
    bool IsLatest);

/// <summary>引用影响面条目（哪些智能体的哪些版本绑定）。</summary>
public sealed record AiSkillReferenceVo(long AgentId, string AgentName, int VersionNo, string Status);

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

    /// <summary>写操作（上传/启停/删除）成功后失效目录缓存；缓存键细节只在实现侧维护。</summary>
    Task InvalidateAsync(CancellationToken ct = default);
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
