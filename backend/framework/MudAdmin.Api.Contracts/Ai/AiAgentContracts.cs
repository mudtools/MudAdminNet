using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Api.Contracts.Ai;

/// <summary>草稿引用的提示词；Version 是提示词乐观锁版本，可空。</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AiAgentPromptReference(string PromptKey, int? Version = null);

/// <summary>发布快照冻结的提示词正文。</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AiAgentPromptSnapshot(string PromptKey, int Version, string Content);

/// <summary>冻结的模型采样参数；null 表示使用模型资产当前默认值。</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AiAgentModelParameters(
    double? Temperature = null,
    double? TopP = null,
    int? MaxOutputTokens = null,
    string? ReasoningEffort = null,
    string? ReasoningOutput = null);

/// <summary>发布体检项级别；Blocking 阻止发布，Warning 需前端二次确认后可继续。</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public static class AiAgentPublishIssueLevels
{
    public const string Blocking = "blocking";
    public const string Warning = "warning";
}

/// <summary>发布体检项；Blocking 阻止发布，Warning 需前端二次确认后可继续。</summary>
public sealed record AiAgentPublishIssue(string Code, string Level, string Message);

public sealed record AiAgentPublishCheckResult(IReadOnlyList<AiAgentPublishIssue> Issues)
{
    [JsonIgnore]
    public bool HasBlocking => Issues.Any(item => item.Level == AiAgentPublishIssueLevels.Blocking);
}

/// <summary>
/// 知识召回配置。Ids 只用于草稿入参；持久化草稿与发布快照均不写 Ids，知识引用唯一真相是关系表。
/// RecallEnabled=false 完全不检索；StrictNoHit=true 时未命中直接回复 NoHitReply 并短路模型与工具。
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AiAgentKnowledgeConfig(
    bool RecallEnabled = true,
    int TopK = 5,
    double Threshold = 0.2,
    string? NoHitReply = null,
    bool StrictNoHit = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<long>? Ids = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? RerankModelKey = null);

/// <summary>
/// 工具、技能包与 MCP 服务标识。
/// <para>
/// <paramref name="McpServerIds"/> 与 <paramref name="SkillPackageIds"/> 只用于草稿入参与发布体检回填，
/// <b>不写入持久化配置 JSON</b>；引用唯一真相是 <c>ai_agent_skill_ref</c> / MCP 关系表
/// （与知识库引用同口径）。
/// </para>
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AiAgentSkillsConfig(
    IReadOnlyList<string>? ToolNames = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? McpServerIds = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<long>? SkillPackageIds = null);

/// <summary>智能体编排模式：<paramref name="SingleAgent"/> 单智能体；<paramref name="Hierarchical"/> 父调用子（子智能体即工具）。</summary>
public static class AiAgentModes
{
    public const string SingleAgent = "single";
    public const string Hierarchical = "hierarchical";

    /// <summary>是否合法取值</summary>
    public static bool IsValid(string? value)
        => string.Equals(value, SingleAgent, StringComparison.Ordinal)
           || string.Equals(value, Hierarchical, StringComparison.Ordinal);

    /// <summary>归一化为小写；未知值返回 null（由调用方报错）。</summary>
    public static string? Normalize(string? value)
        => value?.Trim().ToLowerInvariant() is { } mode && IsValid(mode) ? mode : null;
}

/// <summary>
/// 编排预算与多智能体引用。
/// <paramref name="SubAgentIds"/> 只用于草稿入参与发布体检，<b>不写入持久化配置 JSON</b>；
/// 运行时引用唯一真相是 <c>ai_agent_sub_agent_ref</c> 关系表（与知识库/MCP 引用同口径）。
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AiAgentOrchestrationConfig(
    int MaxMessages = 20,
    int MaxContextChars = 24_000,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<long>? SubAgentIds = null,
    /// <summary>子智能体引用最大深度（1–8，缺省 8；纯内部调优不落配置）</summary>
    int? MaxReferenceDepth = null);

/// <summary>基础交互配置。</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AiAgentQuestionRecommend(bool Enabled = true, string? Prompt = null);/// <summary>智能体级长期记忆开关（与部署级 Ai:Memory:Enabled 取 AND；缺失视为开启）。</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AiAgentMemoryConfig(bool Enabled = true);

/// <summary>
/// 智能体治理配置（PRD-AI对话智能体可用性修复与模型选择重构）：
/// 会话层覆盖边界。<paramref name="AllowModelOverride"/> = 是否允许用户在对话页切换模型；
/// 缺失视为允许（种子与既有发布快照反序列化为 null 时不锁）。降级链属治理行为，不受此开关约束。
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AiAgentGovernanceConfig(bool AllowModelOverride = true);

/// <summary>会话工作模式：<paramref name="Default"/> 常规；<paramref name="Plan"/> 先规划后执行；<paramref name="Ask"/> 只答疑不发起写操作。</summary>
public static class AiChatModes
{
    public const string Default = "default";
    public const string Plan = "plan";
    public const string Ask = "ask";

    /// <summary>是否合法取值</summary>
    public static bool IsValid(string? value)
        => value is Default or Plan or Ask;

    /// <summary>归一化；缺失/未知按 <see cref="Default"/> 处理。</summary>
    public static string Normalize(string? value)
        => value?.Trim().ToLowerInvariant() is { } mode && IsValid(mode) ? mode : Default;
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AiAgentBasicConfig(
    string? OpenScript = null,
    IReadOnlyList<string>? OpenQuestions = null,
    IReadOnlyList<string>? Commands = null,
    AiAgentQuestionRecommend? QuestionRecommend = null,
    string? BackgroundImg = null,
    AiAgentMemoryConfig? Memory = null,
    /// <summary>会话工作模式（default/plan/ask，缺省 default）；映射到平台槽位协议段</summary>
    string? ChatMode = null);

/// 最小智能体草稿配置。</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AiAgentDraftConfig(
    string Mode = "single",
    string ModelKey = "",
    AiAgentPromptReference? Prompt = null,
    AiAgentModelParameters? Parameters = null,
    AiAgentKnowledgeConfig? Knowledge = null,
    AiAgentSkillsConfig? Skills = null,
    AiAgentOrchestrationConfig? Orchestration = null,
    AiAgentBasicConfig? Basic = null,
    AiAgentGovernanceConfig? Governance = null);

/// <summary>不可变发布快照；知识与 MCP 引用分别由 AgentKnowledgeRef、AgentMcpRef 单独读取。</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AiAgentSnapshot(
    string Mode,
    string ModelKey,
    AiAgentPromptSnapshot Prompt,
    AiAgentModelParameters Parameters,
    AiAgentKnowledgeConfig Knowledge,
    AiAgentSkillsConfig Skills,
    AiAgentOrchestrationConfig Orchestration,
    AiAgentBasicConfig Basic,
    AiAgentGovernanceConfig? Governance = null);

/// <summary>
/// 聊天/检索运行时消费的已发布智能体，不依赖聊天会话、MCP 或模型注册表。
/// 知识库与 MCP 服务引用<b>只</b>来自归一关系表，快照 JSON 不保存这两类 ID。
/// </summary>
public sealed record AiPublishedAgent(
    long AgentId,
    long AgentVersionId,
    string AgentKey,
    string Name,
    string? Description,
    int VersionNo,
    string ConfigHash,
    AiAgentSnapshot Config,
    IReadOnlyList<long> KnowledgeIds,
    IReadOnlyList<string>? McpServerIds = null,
    /// <summary>子智能体引用（来自归一关系表，按发布版本冻结）；快照 JSON 不保存 ID</summary>
    IReadOnlyList<long>? SubAgentIds = null,
    /// <summary>
    /// 技能包引用（来自 <c>ai_agent_skill_ref</c>，含发布时冻结的技能版本）；
    /// 运行期按「ID + 版本」读正文，快照 JSON 不保存 ID（PRD-23 §3.5）
    /// </summary>
    IReadOnlyList<AiSkillPackageRef>? SkillRefs = null,
    IReadOnlySet<string>? VisibleDomains = null,
    string? Icon = null)
{
    /// <summary>
    /// 运行时工具裁剪口径：工具名取快照，MCP 服务 ID 由关系表回填。
    /// 调用方统一使用该属性，避免快照与关系表两套口径漂移。
    /// </summary>
    public AiAgentSkillsConfig RuntimeSkills => (Config.Skills ?? new AiAgentSkillsConfig()) with
    {
        McpServerIds = McpServerIds is { Count: > 0 } ? McpServerIds : null,
        SkillPackageIds = SkillRefs is { Count: > 0 }
            ? SkillRefs.Select(reference => reference.SkillPackageId).ToArray()
            : null
    };

    /// <summary>
    /// 当前端是否可用（<paramref name="domain"/> 为空按管理端处理）。
    /// 与 <c>SysAiAgent.AllowsDomain</c> 同语义；此处不依赖 Domain 层故内置常量。
    /// </summary>
    public bool IsVisibleIn(string? domain)
    {
        var target = string.IsNullOrWhiteSpace(domain) ? AiAgentDomains.Admin : domain.Trim().ToLowerInvariant();
        return VisibleDomains is { Count: > 0 } domains && domains.Contains(target);
    }
}

/// <summary>智能体适用端取值（与 <c>SysAiAgent.SupportedDomains</c> 保持一致）。</summary>
public static class AiAgentDomains
{
    public const string Admin = "admin";
    public const string Biz = "biz";
    public const string App = "app";
}

/// <summary>
/// 已发布智能体与冻结快照的纯读端口。
/// 带 <c>domain</c> 的重载按适用端过滤：对话与运行时信息<b>必须</b>使用它，
/// 不带 domain 的重载仅供治理侧全量读取（智能体配置页、版本对比）。
/// </summary>
public interface IAiAgentRuntimeReader
{
    Task<AiPublishedAgent?> GetAsync(long agentId, CancellationToken ct = default);

    Task<AiPublishedAgent?> GetByKeyAsync(string agentKey, CancellationToken ct = default);

    Task<IReadOnlyList<AiPublishedAgent>> ListPublishedAsync(CancellationToken ct = default);

    /// <summary>按适用端读取（<paramref name="domain"/> 为空按管理端处理）</summary>
    Task<AiPublishedAgent?> GetAsync(long agentId, string? domain, CancellationToken ct = default);

    /// <summary>按适用端读取（<paramref name="domain"/> 为空按管理端处理）</summary>
    Task<AiPublishedAgent?> GetByKeyAsync(string agentKey, string? domain, CancellationToken ct = default);

    /// <summary>按适用端列出已发布智能体</summary>
    Task<IReadOnlyList<AiPublishedAgent>> ListPublishedAsync(string? domain, CancellationToken ct = default);

    /// <summary>
    /// 按 ID 批量读取已发布智能体（子智能体工具装配用）；
    /// <paramref name="domain"/> 非空时按适用端过滤，未发布/不可见的 ID 直接缺席。
    /// </summary>
    Task<IReadOnlyList<AiPublishedAgent>> ListPublishedByIdsAsync(IReadOnlyCollection<long> agentIds,
        string? domain, CancellationToken ct = default);

    /// <summary>
    /// 按草稿版本 ID 读取快照（配置页「草稿预览对话」专用，PRD-24 F1）：
    /// 校验快照哈希并回填引用关系，适用端恒为管理端；草稿不存在时返回 null。
    /// 与已发布读取<b>不共用状态过滤</b>：停用的资产仍允许在配置页调试。
    /// </summary>
    Task<AiPublishedAgent?> GetDraftAsync(long agentVersionId, CancellationToken ct = default);

    /// <summary>
    /// 存在"与已发布快照语义不一致草稿"的智能体 ID 集合。
    /// 仅供管理端展示"有未发布改动"提示，对话与检索链路不得使用。
    /// </summary>
    Task<IReadOnlySet<long>> ListPendingDraftAgentIdsAsync(
        IReadOnlyCollection<long> agentIds, CancellationToken ct = default);
}

/// <summary>内置智能体稳定标识。</summary>
public static class AiBuiltInAgent
{
    public const string SystemAssistantKey = "system-assistant";
    public const string SystemAssistantPromptKey = "system.assistant";
    public const string DefaultModelKey = "system-default";
}

/// <summary>发布配置与草稿配置共用的确定性 JSON/SHA-256 口径。</summary>
public static class AiAgentConfigJson
{
    private static readonly JsonSerializerOptions Options =
        JsonDefaults.CreateWeb(o => o.UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow);

    public static string Serialize<T>(T config) => JsonSerializer.Serialize(config, Options);

    public static T Deserialize<T>(string json) => JsonSerializer.Deserialize<T>(json, Options)
        ?? throw new JsonException("配置 JSON 不能为空");

    public static string ComputeHash(string json) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(json)));
}

/// <summary>安装种子声明跨层传递用 DTO；内容在 InstallSeedData.cs 单一来源声明。</summary>
public sealed record AiPromptSeed(long Id, string PromptKey, string Name, string Content, string? Remark = null);

public sealed record AiAgentSeed(long Id, string AgentKey, string Name, string? Description, bool IsBuiltIn,
    string? VisibleDomains = null, string? Icon = null);

public sealed record AiAgentVersionSeed(long Id, long AgentId, int VersionNo, AiAgentSnapshot Config);

/// <summary>
/// 模型模板预设安装种子（<c>sys_ai_provider_model_preset</c>）：与前端 provider-presets 对齐的后端真源，
/// 只补缺、不覆盖运营改动；ID 固定以便重建后仍指向同一行。
/// </summary>
public sealed record AiProviderModelPresetSeed(
    long Id,
    string Provider,
    string ModelType,
    string ModelName,
    int? Dimension,
    bool SupportsTools,
    string? BaseUrl,
    string? DocsUrl,
    int Sort);

/// <summary>
/// 内置资产种子包：<see cref="Prompts"/> 是集合（核心助手提示词 + 平台槽位提示词），
/// <see cref="Agent"/>/<see cref="Version"/> 仍是一套内置智能体（槽位提示词不被任何智能体引用），
/// <see cref="ProviderModelPresets"/> 是模型模板预设目录（只补缺）。
/// </summary>
public sealed record AiAssetSeedBundle(
    IReadOnlyList<AiPromptSeed> Prompts,
    AiAgentSeed Agent,
    AiAgentVersionSeed Version,
    IReadOnlyList<AiProviderModelPresetSeed>? ProviderModelPresets = null)
{
    /// <summary>
    /// 执行端空种子包：AiWorker 只注册 AI 资产持久化端口（IAiAgentKnowledgeStore 等），
    /// 不参与安装期补种；种子声明仍归 Web 组合根的 AiAssetInstallSeeds（docs §9.5.2）。
    /// </summary>
    public static AiAssetSeedBundle Empty { get; } = new([], null!, null!);
}
