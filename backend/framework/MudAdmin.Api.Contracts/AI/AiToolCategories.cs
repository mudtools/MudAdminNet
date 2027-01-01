namespace MudAdmin.Api.Contracts.AI;

/// <summary>
/// AI 工具来源大类：管理端筛选、图标与颜色映射的唯一稳定口径。
/// 由工具授权键前缀统一解析，前端不再按中文来源名或前缀自行猜测。
/// </summary>
public static class AiToolCategories
{
    public const string Builtin = "builtin";
    public const string Business = "business";
    public const string Agent = "agent";
    public const string Skill = "skill";
    public const string Retrieval = "retrieval";
    public const string Information = "information";
    public const string Sandbox = "sandbox";
    public const string Mcp = "mcp";

    /// <summary>全部 8 个来源大类（稳定顺序）。</summary>
    public static IReadOnlyList<string> All { get; } =
        [Builtin, Business, Agent, Skill, Retrieval, Information, Sandbox, Mcp];

    /// <summary>
    /// 解析工具授权键对应的来源大类；未登记前缀直接抛异常，避免静默归入某一类导致来源归类失真。
    /// </summary>
    public static string Resolve(string toolKey)
    {
        if (string.IsNullOrWhiteSpace(toolKey))
        {
            throw new ArgumentException("工具授权键不能为空", nameof(toolKey));
        }

        if (toolKey.StartsWith(AiToolKeys.BuiltinKeyPrefix, StringComparison.Ordinal))
        {
            return Builtin;
        }

        if (toolKey.StartsWith(AiToolKeys.BusinessKeyPrefix, StringComparison.Ordinal))
        {
            return Business;
        }

        if (toolKey.StartsWith(AiToolKeys.AgentKeyPrefix, StringComparison.Ordinal))
        {
            return Agent;
        }

        if (toolKey.StartsWith(AiToolKeys.SkillKeyPrefix, StringComparison.Ordinal))
        {
            return Skill;
        }

        if (toolKey.StartsWith(AiToolKeys.RetrievalKeyPrefix, StringComparison.Ordinal))
        {
            return Retrieval;
        }

        if (toolKey.StartsWith(AiToolKeys.WebKeyPrefix, StringComparison.Ordinal)
            || string.Equals(toolKey, AiToolKeys.SqlQuery, StringComparison.Ordinal))
        {
            return Information;
        }

        if (toolKey.StartsWith(AiToolKeys.SandboxKeyPrefix, StringComparison.Ordinal))
        {
            return Sandbox;
        }

        if (toolKey.StartsWith(AiToolKeys.McpKeyPrefix, StringComparison.Ordinal))
        {
            return Mcp;
        }

        throw new ArgumentException($"未登记的工具授权键前缀：{toolKey}", nameof(toolKey));
    }
}

/// <summary>
/// 工具展示用效果类型（与运行期并发口径 <c>WritesData</c> 解耦，禁止直接复用后者做风险标签）。
/// 宁可对部分工具不显示效果徽章，也不给出错误的「只读」安全暗示。
/// </summary>
public static class AiToolEffectKinds
{
    /// <summary>只读查询（仅对逐一核实无外部副作用的工具显式标注）。</summary>
    public const string Read = "read";

    /// <summary>生成写提案、需用户确认后才落业务数据。</summary>
    public const string Proposal = "proposal";

    /// <summary>代码/命令执行。</summary>
    public const string Code = "code";

    /// <summary>外部网络出站访问。</summary>
    public const string Network = "network";

    /// <summary>副作用由外部定义（MCP、子智能体、技能外部能力）。</summary>
    public const string External = "external";

    /// <summary>未显式归类；对外返回 null，前端不渲染效果标签。</summary>
    public const string Unspecified = "unspecified";
}
