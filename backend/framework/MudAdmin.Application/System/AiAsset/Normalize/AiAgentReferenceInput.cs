namespace MudAdmin.Application.System.AiAsset.Normalize;

/// <summary>
/// 引用来源：草稿入参的引用由配置段声明；快照回填的引用来自关系表（快照 JSON 已剥离）。
/// 两者对"空引用"的容忍度不同，归一时必须显式区分，不能靠可空参数推断。
/// </summary>
internal enum AiAgentReferenceOrigin
{
    /// <summary>草稿入参：引用由配置 JSON 声明，空引用即用户漏配，直接拒绝。</summary>
    Draft,

    /// <summary>快照回填：引用来自关系表，允许暂时为空，是否缺失交由发布校验裁决。</summary>
    SnapshotBackfill
}

/// <summary>
/// 一次归一的引用输入：知识库集合与子智能体/技能两组引用及其各自来源。
/// 两组引用相互独立，快照回填允许只覆盖其中一类，来源必须逐类显式给出。
/// </summary>
internal sealed record AiAgentReferenceInput(
    IReadOnlyList<long>? KnowledgeIds = null,
    IReadOnlyList<long>? SubAgentIds = null,
    AiAgentReferenceOrigin SubAgentOrigin = AiAgentReferenceOrigin.Draft,
    IReadOnlyList<long>? SkillVersionIds = null,
    AiAgentReferenceOrigin SkillOrigin = AiAgentReferenceOrigin.Draft);
