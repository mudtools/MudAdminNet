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

/// <summary>一次归一的引用输入：来源 + 知识库 / 子智能体 / 技能版本三组集合。</summary>
internal sealed record AiAgentReferenceInput(AiAgentReferenceOrigin Origin,
    IReadOnlyList<long>? KnowledgeIds = null, IReadOnlyList<long>? SubAgentIds = null,
    IReadOnlyList<long>? SkillVersionIds = null);
