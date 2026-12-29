using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Api.Contracts.AI;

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

/// <summary>
/// 发布体检问题。<paramref name="NodeId"/>/<paramref name="Field"/> 仅编排编译类问题携带，
/// 与 <see cref="AiOrchestrationCompileIssue"/> 的二元组一致，供前端在画布上回显定位；其余规则可空。
/// </summary>
public sealed record AiAgentPublishIssue(
    string Code,
    string Level,
    string Message,
    string? NodeId = null,
    string? Field = null);

public sealed record AiAgentPublishCheckResult(IReadOnlyList<AiAgentPublishIssue> Issues)
{
    [JsonIgnore]
    public bool HasBlocking => Issues.Any(item => item.Level == AiAgentPublishIssueLevels.Blocking);
}

/// <summary>知识召回配置：Ids 仅草稿入参，持久化草稿与发布快照均不写，知识引用唯一真相是关系表；
/// RecallEnabled=false 完全不检索，StrictNoHit=true 未命中直接回复 NoHitReply 并短路模型与工具。
/// RetrievalMode/AgenticDepth 随发布快照冻结；缺失按 prefetch/medium 兼容旧快照。</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AiAgentKnowledgeConfig(
    bool RecallEnabled = true,
    int TopK = 5,
    double Threshold = 0.2,
    string? NoHitReply = null,
    bool StrictNoHit = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<long>? Ids = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? RerankModelKey = null,
    /// <summary>检索模式（prefetch/agentic）；缺失按 prefetch，运行时受部署开关 Ai:Rag:AgenticRetrievalEnabled 总闸约束。</summary>
    string? RetrievalMode = null,
    /// <summary>Agentic 检索深度（low/medium/high）；缺失按 medium，仅在 agentic 模式生效。</summary>
    string? AgenticDepth = null);

/// <summary>检索模式：<paramref name="Prefetch"/> 准备阶段单次预注入（现状）；<paramref name="Agentic"/> 检索工具化 + 模型自主多步检索。</summary>
public static class AiRetrievalModes
{
    public const string Prefetch = "prefetch";
    public const string Agentic = "agentic";

    public static bool IsValid(string? value)
        => value is Prefetch or Agentic;

    /// <summary>归一化；缺失/未知按 <see cref="Prefetch"/> 处理。</summary>
    public static string Normalize(string? value)
        => value?.Trim().ToLowerInvariant() is { } mode && IsValid(mode) ? mode : Prefetch;
}

/// <summary>Agentic 检索深度：映射检索轮次上限、墙钟预算与检索字符预算。</summary>
public static class AiAgenticDepths
{
    public const string Low = "low";
    public const string Medium = "medium";
    public const string High = "high";

    public static bool IsValid(string? value)
        => value is Low or Medium or High;

    /// <summary>归一化；缺失/未知按 <see cref="Medium"/> 处理。</summary>
    public static string Normalize(string? value)
        => value?.Trim().ToLowerInvariant() is { } depth && IsValid(depth) ? depth : Medium;
}

/// <summary>工具、技能与 MCP 服务标识。McpServerIds/SkillVersionIds 仅用于草稿入参与发布体检回填，不写入持久化配置 JSON；
/// 引用唯一真相是 ai_agent_skill_ref / MCP 关系表（与知识库引用同口径）。</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AiAgentSkillsConfig(
    IReadOnlyList<string>? ToolNames = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? McpServerIds = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<long>? SkillVersionIds = null);

/// <summary>智能体编排模式：<paramref name="SingleAgent"/> 单智能体；<paramref name="Hierarchical"/> 父调用子（子智能体即工具）。</summary>
public static class AiAgentModes
{
    public const string SingleAgent = "single";
    public const string Hierarchical = "hierarchical";

    public static bool IsValid(string? value)
        => string.Equals(value, SingleAgent, StringComparison.Ordinal)
           || string.Equals(value, Hierarchical, StringComparison.Ordinal);

    /// <summary>归一化为小写；未知值返回 null（由调用方报错）。</summary>
    public static string? Normalize(string? value)
        => value?.Trim().ToLowerInvariant() is { } mode && IsValid(mode) ? mode : null;
}

/// <summary>编排预算与多智能体引用。SubAgentIds 仅用于草稿入参与发布体检，不写入持久化配置 JSON；
/// 运行时引用唯一真相是 ai_agent_sub_agent_ref 关系表（与知识库/MCP 引用同口径）。</summary>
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

/// <summary>智能体治理配置（会话层覆盖边界）：AllowModelOverride 控制对话页能否切换模型，缺失视为允许
/// （种子与既有发布快照反序列化为 null 时不锁）；降级链属治理行为，不受此开关约束。</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AiAgentGovernanceConfig(bool AllowModelOverride = true);

/// <summary>会话工作模式：<paramref name="Default"/> 常规；<paramref name="Plan"/> 先规划后执行；<paramref name="Ask"/> 只答疑不发起写操作。</summary>
public static class AiChatModes
{
    public const string Default = "default";
    public const string Plan = "plan";
    public const string Ask = "ask";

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

/// <summary>最小智能体草稿配置。</summary>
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
    AiAgentGovernanceConfig? Governance = null,
    /// <summary>
    /// 编排模式：与 <see cref="Mode"/>（single/hierarchical）语义隔离，缺省 config；
    /// 置于末尾以避免既有位置参数调用点大面积改写。
    /// </summary>
    string OrchestrationMode = "config",
    AiWorkflowDsl? Workflow = null);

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
    AiAgentGovernanceConfig? Governance = null,
    /// <summary>
    /// 编排模式：发布时冻结、运行期只读；缺失按 config 处理（既有快照兼容）。
    /// </summary>
    string OrchestrationMode = "config",
    AiWorkflowDsl? Workflow = null);

/// <summary>聊天/检索运行时消费的已发布智能体，不依赖聊天会话、MCP 或模型注册表；
/// 知识库与 MCP 服务引用只来自归一关系表，快照 JSON 不保存这两类 ID。</summary>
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
    /// <summary>技能引用（ai_agent_skill_ref，指向技能版本行 ID）；运行期按 ID 精确读该行，快照 JSON 不保存 ID。</summary>
    IReadOnlyList<long>? SkillRefs = null,
    IReadOnlySet<string>? VisibleDomains = null,
    string? Icon = null)
{
    /// <summary>运行时工具裁剪口径：工具名取快照，MCP 服务 ID 由关系表回填；调用方统一用本属性，避免两套口径漂移。</summary>
    public AiAgentSkillsConfig RuntimeSkills => (Config.Skills ?? new AiAgentSkillsConfig()) with
    {
        McpServerIds = McpServerIds is { Count: > 0 } ? McpServerIds : null,
        SkillVersionIds = SkillRefs is { Count: > 0 } ? SkillRefs.ToArray() : null
    };

    /// <summary>当前端是否可用（domain 为空按管理端处理）；与 SysAiAgent.AllowsDomain 同语义，此处内置常量。</summary>
    public bool IsVisibleIn(string? domain)
    {
        var target = string.IsNullOrWhiteSpace(domain) ? AiAgentDomains.Admin : domain.Trim().ToLowerInvariant();
        return VisibleDomains is { Count: > 0 } domains && domains.Contains(target);
    }
}

/// <summary>已发布智能体与冻结快照的纯读端口。带 domain 的重载按适用端过滤（对话与运行时信息必须使用）；
/// 不带 domain 的重载仅供治理侧全量读取（配置页、版本对比）。</summary>
public interface IAiAgentRuntimeReader
{
    Task<AiPublishedAgent?> GetAsync(long agentId, CancellationToken ct = default);

    Task<AiPublishedAgent?> GetByKeyAsync(string agentKey, CancellationToken ct = default);

    Task<IReadOnlyList<AiPublishedAgent>> ListPublishedAsync(CancellationToken ct = default);

    /// <summary>按适用端读取（<paramref name="domain"/> 为空按管理端处理）</summary>
    Task<AiPublishedAgent?> GetAsync(long agentId, string? domain, CancellationToken ct = default);

    Task<AiPublishedAgent?> GetByKeyAsync(string agentKey, string? domain, CancellationToken ct = default);

    /// <summary>按适用端列出已发布智能体</summary>
    Task<IReadOnlyList<AiPublishedAgent>> ListPublishedAsync(string? domain, CancellationToken ct = default);

    /// <summary>按 ID 批量读取已发布智能体（子智能体工具装配用）；domain 非空时按适用端过滤，未发布/不可见的 ID 直接缺席。</summary>
    Task<IReadOnlyList<AiPublishedAgent>> ListPublishedByIdsAsync(IReadOnlyCollection<long> agentIds,
        string? domain, CancellationToken ct = default);

    /// <summary>按草稿版本 ID 读取快照：校验哈希并回填引用关系，适用端恒为管理端，不存在返回 null；
    /// 与已发布读取不共用状态过滤（停用资产仍允许在配置页调试）。</summary>
    Task<AiPublishedAgent?> GetDraftAsync(long agentVersionId, CancellationToken ct = default);

    /// <summary>
    /// 按已发布版本 ID 读取快照（评测/回放按评测集绑定的历史发布版本复现被测行为）：
    /// 校验哈希并回填引用关系，资产启停/适用端不做过滤（评测执行侧由调用方权限守护），不存在返回 null。
    /// </summary>
    Task<AiPublishedAgent?> GetPublishedVersionAsync(long agentVersionId, CancellationToken ct = default);

    /// <summary>存在与已发布快照语义不一致草稿的智能体 ID 集合；仅供管理端展示提示，对话与检索链路不得使用。</summary>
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

/// <summary>模型模板预设安装种子（sys_ai_provider_model_preset）：与前端 provider-presets 对齐的后端真源，
/// 只补缺、不覆盖运营改动；ID 固定以便重建后仍指向同一行。</summary>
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

/// <summary>内置资产种子包：Prompts 是集合（核心助手提示词 + 平台槽位提示词），Agent/Version 是一套内置智能体
/// （槽位提示词不被任何智能体引用），ProviderModelPresets 是模型模板预设目录（只补缺）。</summary>
public sealed record AiAssetSeedBundle(
    IReadOnlyList<AiPromptSeed> Prompts,
    AiAgentSeed Agent,
    AiAgentVersionSeed Version,
    IReadOnlyList<AiProviderModelPresetSeed>? ProviderModelPresets = null)
{
    /// <summary>执行端空种子包：AiWorker 只注册 AI 资产持久化端口，不参与安装期补种；种子声明仍归 Web 组合根 AiAssetInstallSeeds。</summary>
    public static AiAssetSeedBundle Empty { get; } = new([], null!, null!);
}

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
