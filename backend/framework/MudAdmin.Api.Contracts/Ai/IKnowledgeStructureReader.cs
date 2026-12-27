namespace MudAdmin.Api.Contracts.Ai;

/// <summary>
/// 结构树读取查询：<c>path</c> 为空表示从根开始；<c>depth</c> 为本次下钻层数（调用方需自行限制上限）。
/// <para><see cref="AllowedKnowledgeIds"/> 为智能体发布快照绑定的库集合；非空时解析出的目标库必须落在集合内，
/// 避免仅凭 documentId 定位到绑定外库。</para>
/// </summary>
public sealed record KnowledgeStructureQuery(
    long UserId,
    long? KnowledgeId,
    long? DocumentId,
    string? Path,
    int Depth,
    IReadOnlyList<long>? AllowedKnowledgeIds = null);

/// <summary>
/// 结构节点引用分段的定位元数据：由读取端按已就绪分段回表补齐，
/// 使导航命中的证据与 read_chunk / search_knowledge 的引用同口径（可给出分段号与文件名）；
/// 未回表到的分段不在列表中，调用方按缺失退化。
/// </summary>
public sealed record KnowledgeStructureChunkMeta(long ChunkId, int ChunkNo, string FileName, string? Heading);

/// <summary>
/// 结构树节点切片项；<see cref="ChunkRefs"/> 为该节点覆盖的分段主键，供 read_chunk 精读；
/// <see cref="Chunks"/> 为其中已回表到定位元数据的分段，按 <see cref="KnowledgeStructureChunkMeta.ChunkId"/> 匹配。
/// </summary>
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
    string? Summary,
    IReadOnlyList<KnowledgeStructureChunkMeta>? Chunks = null);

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
