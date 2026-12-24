namespace MudAdmin.Api.Contracts.Ai;

/// <summary>
/// AI 用量场景标识（落 <c>sys_ai_usage.scene</c>）：同一模型在不同链路的成本需要分开归因，
/// 否则索引期的批量调用会与用户对话混算成功率与耗时。
/// </summary>
public static class AiUsageScenes
{
    /// <summary>用户对话链路（含智能体、子轮与会话内嵌调用）</summary>
    public const string Chat = "chat";

    /// <summary>知识库索引链路（解析后增强、元数据抽取、视觉转录、索引向量化）</summary>
    public const string Index = "index";

    /// <summary>检索链路（召回查询向量化、查询扩展、重排）</summary>
    public const string Retrieval = "retrieval";

    /// <summary>答案 Claim Filter 判定（逐句证据相关性，计入用量与配额）</summary>
    public const string ClaimReview = "claim_review";

    /// <summary>长期记忆向量生成</summary>
    public const string Memory = "memory";

    /// <summary>知识编译链路（结构树/页索引/Wiki 摘要与关键词抽取）</summary>
    public const string Compile = "compile";

    /// <summary>知识图谱链路（实体/关系/本体断言抽取）</summary>
    public const string Graph = "graph";
}
