using MudAdmin.Api.Contracts.Ai;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Modules.AiKnowledge.Domain;

/// <summary>
/// 单篇文档的图谱/本体编译产物集合：物理上以 <c>(knowledge_id, document_id)</c> 为替换单元，
/// 先删后插；<see cref="GraphSkipped"/> / <see cref="OntologySkipped"/> 记录该产物因抽取失败被降级，
/// 编译本身仍完成，只保留文本检索。
/// <para>
/// 关系端点以实体名引用（<see cref="AiKnowledgeExtractedRelation"/>），由持久化层在写入实体行后
/// 解析为实体主键——避免依赖具体提供商的标识回填行为，跨库语义一致。
/// </para>
/// </summary>
[NonPersistentDomainType]
public sealed record AiKnowledgeGraphArtifacts(
    IReadOnlyList<AiKnowledgeEntity> Entities,
    IReadOnlyList<AiKnowledgeExtractedRelation> Relations,
    IReadOnlyList<AiKnowledgeOntologyAssertion> Assertions,
    bool GraphSkipped = false,
    bool OntologySkipped = false)
{
    /// <summary>空产物（开关关闭或抽取失败降级）。</summary>
    public static AiKnowledgeGraphArtifacts Empty(bool graphSkipped = false, bool ontologySkipped = false)
        => new([], [], [], graphSkipped, ontologySkipped);
}
