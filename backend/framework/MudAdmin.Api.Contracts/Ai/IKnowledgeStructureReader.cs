namespace MudAdmin.Api.Contracts.Ai;

/// <summary>
/// 结构树读取查询：<c>path</c> 为空表示从根开始；<c>depth</c> 为本次下钻层数（调用方需自行限制上限）。
/// </summary>
public sealed record KnowledgeStructureQuery(
    long UserId,
    long? KnowledgeId,
    long? DocumentId,
    string? Path,
    int Depth);

/// <summary>结构树节点切片项；<see cref="ChunkRefs"/> 为该节点覆盖的分段主键，供 read_chunk 精读。</summary>
public sealed record KnowledgeStructureNode(
    long NodeId,
    long? ParentId,
    string NodeType,
    string Title,
    int Level,
    int OrderNo,
    string Path,
    int? PageNo,
    IReadOnlyList<long> ChunkRefs,
    string? Summary);

/// <summary>
/// 结构树切片结果：<see cref="Compiled"/> 为 false 时表示该库/文档尚未编译，
/// 工具侧据此返回 <c>not_compiled</c> 并回退向量检索。
/// <para><see cref="ResolvedKnowledgeId"/> / <see cref="ResolvedDocumentId"/> 是读取端按可见性裁决后
/// 实际定位到的库/文档（入参只给一侧时由读取端补全），供工具侧登记证据账本与稳定输出。</para>
/// </summary>
public sealed record KnowledgeStructureSlice(
    bool Compiled,
    string Status,
    string? Message,
    IReadOnlyList<KnowledgeStructureNode> Nodes,
    string? NextPath,
    long? ResolvedKnowledgeId = null,
    long? ResolvedDocumentId = null);

/// <summary>
/// 知识结构只读端口（结构树导航）：实现位于知识模块，工具源与治理端共用；
/// 只暴露已编译产物与可见范围，不读原文、不参与召回替换。
/// </summary>
public interface IKnowledgeStructureReader
{
    Task<KnowledgeStructureSlice> ReadAsync(KnowledgeStructureQuery query, CancellationToken ct = default);
}
