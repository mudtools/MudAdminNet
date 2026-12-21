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
/// 技能资产列表/详情视图（<c>sys_ai_skill</c> + 最新版本摘要）。
/// 列表与详情均返回真实 <see cref="VersionCount"/> 与活动引用数。
/// </summary>
public sealed record AiSkillVo(
    long Id,
    string Name,
    long LatestVersionId,
    int LatestVersionNo,
    string Description,
    string Status,
    int ResourceCount,
    int VersionCount,
    int ActiveReferenceCount,
    DateTime CreateTime,
    DateTime? UpdateTime,
    string Sha256,
    long SizeBytes,
    string? Remark);

/// <summary>
/// 技能上传结果：<see cref="Created"/> = false 表示内容与既有版本一致（幂等命中，未新建版本行）。
/// </summary>
public sealed record AiSkillUploadResult(long SkillId, long VersionId, string Name, int VersionNo, bool Created,
    string Message);

/// <summary>
/// 运行时技能版本（已启用技能下的未删除版本）；<see cref="Content"/> 是 SKILL.md 正文（不可信内容）。
/// </summary>
public sealed record AiPublishedSkill(
    long Id,
    long SkillId,
    string Name,
    int Version,
    string Description,
    string Content,
    IReadOnlyList<AiSkillResourceSummary> Resources,
    /// <summary>源 ZIP 的 OSS 对象 ID（资源按需读取用；0 表示无源文件）。</summary>
    long ZipOssId = 0,
    /// <summary>frontmatter 结构化元数据（旧包为空对象）。</summary>
    AiSkillMetadataDto? Metadata = null);

/// <summary>技能资源清单条目（运行期只读；不注入全文）。</summary>
public sealed record AiSkillResourceSummary(string Path, long Bytes, string? Summary = null);

/// <summary>文本资源预览（仅白名单文本扩展名、单文件受上限约束）。</summary>
public sealed record AiSkillResourceContentVo(string Path, long Bytes, string Content);

/// <summary>版本历史条目（同一技能下的单个版本快照）。</summary>
public sealed record AiSkillVersionVo(
    long Id,
    int VersionNo,
    string Description,
    long SizeBytes,
    string Sha256,
    string? Remark,
    string Source,
    DateTime CreateTime,
    long? CreateBy,
    bool IsLatest,
    int ActiveReferenceCount,
    int ResourceCount);

/// <summary>
/// 版本依赖诊断：声明依赖在当前环境中不可用的项（工具已下线、权限未登记、MCP 未启用）。
/// 与发布校验不同，诊断只报告不拒绝，供详情页提示运行期可用性风险。
/// </summary>
public sealed record AiSkillDependencyDiagnosticsDto(
    IReadOnlyList<string> MissingTools,
    IReadOnlyList<string> MissingPermissions,
    IReadOnlyList<string> UnavailableMcpServers);

/// <summary>版本详情（含正文与资源明细）。</summary>
public sealed record AiSkillVersionDetailVo(
    long Id,
    long SkillId,
    string SkillName,
    int VersionNo,
    string Description,
    string Content,
    long SizeBytes,
    string Sha256,
    string? Remark,
    string Source,
    DateTime CreateTime,
    long? CreateBy,
    bool IsLatest,
    int ActiveReferenceCount,
    IReadOnlyList<AiSkillResourceSummary> ResourceDetails,
    AiSkillMetadataDto? Metadata = null,
    AiSkillDependencyDiagnosticsDto? Dependency = null);

/// <summary>引用影响面条目（含智能体版本状态与绑定的技能版本号）。</summary>
public sealed record AiSkillReferenceVo(
    long AgentId,
    string AgentName,
    string? AgentKey,
    long AgentVersionId,
    int AgentVersionNo,
    string AgentVersionStatus,
    long SkillVersionId,
    int SkillVersionNo);

/// <summary>已绑定版本解析结果（供智能体弹窗区分升级/停用/删除）。</summary>
public sealed record AiSkillBindInfoVo(
    long VersionId,
    long SkillId,
    string SkillName,
    int VersionNo,
    string Description,
    long? LatestVersionId,
    int? LatestVersionNo,
    string SkillStatus,
    bool Deleted);

/// <summary>
/// 技能效果指标（区间 [begin, end)）：加载次数、涉及会话数、引导工具调用数、被裁剪次数。
/// </summary>
public sealed record AiSkillMetricsVo(
    long SkillId,
    int LoadCount,
    int SessionCount,
    int GuidedToolCallCount,
    int TrimmedCount);

/// <summary>
/// 技能运行时目录：按版本 ID 批量读取启用技能下的版本正文，供工具目录注册 <c>skill_{name}</c> 工具。
/// </summary>
public interface IAiSkillCatalog
{
    /// <summary>全部启用技能的最新版本（工具授权目录用）。</summary>
    Task<IReadOnlyList<AiPublishedSkill>> ListEnabledAsync(CancellationToken ct = default);

    /// <summary>按版本 ID 批量读取启用技能的版本；不存在、已删除或父技能停用的 ID 直接缺席。</summary>
    Task<IReadOnlyList<AiPublishedSkill>> ListEnabledByIdsAsync(IReadOnlyCollection<long> ids,
        CancellationToken ct = default);

    /// <summary>写操作（上传/编辑/回滚/启停/删除）成功后失效目录缓存。</summary>
    Task InvalidateAsync(CancellationToken ct = default);
}
