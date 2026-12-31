using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.Modules.AiKnowledge.Persistence.Indexing;
using MudAdmin.Modules.AiKnowledge.Tests.Testing;

namespace MudAdmin.Modules.AiKnowledge.Tests.Persistence;

/// <summary>
/// 外部向量 outbox 装载查询契约：只上传有效且维度匹配的向量；删除墓碑 ID 覆盖目标代次全部可见块，
/// 与向量有效性解耦（缺向量块历史上可能写入过远端，漏清会留脏数据）。
/// </summary>
public sealed class AiKnowledgeVectorOutboxWriterTests : IDisposable
{
    private const long KnowledgeId = 100;
    private const long DocumentId = 200;
    private const long TargetId = 500;

    private readonly TestSqliteDatabase _database = new("ai_vector_outbox_writer");
    private readonly AiKnowledgeVectorOutboxWriter _writer;

    public AiKnowledgeVectorOutboxWriterTests()
    {
        _database.Fsql.CodeFirst.SyncStructure<AiKnowledgeChunk>();
        _database.Fsql.CodeFirst.SyncStructure<AiKnowledgeVectorTarget>();
        _writer = new AiKnowledgeVectorOutboxWriter(_database.Fsql);
    }

    public void Dispose() => _database.Dispose();

    [Fact]
    public async Task 上传记录只装载有效且维度匹配的向量块()
    {
        await InsertAsync(Chunk(1, 1, "正常块", Floats(1f, 0f), AiKnowledgeChunkVectorStatus.Embedded,
            generation: 1));
        await InsertAsync(Chunk(2, 2, "预算缺向量块", [], AiKnowledgeChunkVectorStatus.SkippedBlocksBudget,
            generation: 1, reasonCode: AiKnowledgeVectorReasonCodes.BlocksBudget));
        await InsertAsync(Chunk(3, 3, "维度不符块", Floats(1f, 0f, 0f), AiKnowledgeChunkVectorStatus.Embedded,
            generation: 1));
        await InsertAsync(Chunk(4, 4, "旧代次有效块", Floats(0f, 1f), AiKnowledgeChunkVectorStatus.Embedded,
            generation: 2));

        var records = await _writer.LoadVectorRecordsAsync(Target(dimension: 2), CancellationToken.None);

        var record = Assert.Single(records);
        Assert.Equal(1, record.ChunkId);
    }

    [Fact]
    public async Task 墓碑ID覆盖目标代次全部可见块且不读向量大字段()
    {
        await InsertAsync(Chunk(1, 1, "正常块", Floats(1f, 0f), AiKnowledgeChunkVectorStatus.Embedded,
            generation: 1));
        await InsertAsync(Chunk(2, 2, "缺向量块", [], AiKnowledgeChunkVectorStatus.FailedWindow,
            generation: 1, reasonCode: AiKnowledgeVectorReasonCodes.WindowExhausted));
        await InsertAsync(Chunk(3, 3, "隐藏父行", Floats(1f, 0f), AiKnowledgeChunkVectorStatus.NotApplicableHidden,
            generation: 1, isVisible: false));
        await InsertAsync(Chunk(4, 4, "旧代次块", Floats(1f, 0f), AiKnowledgeChunkVectorStatus.Embedded,
            generation: 2));

        var ids = await _writer.LoadVectorIdsAsync(Target(dimension: 2), CancellationToken.None);

        Assert.Equal(2, ids.Count);
        Assert.Contains(ids, id => id.EndsWith(":1", StringComparison.Ordinal));
        Assert.Contains(ids, id => id.EndsWith(":2", StringComparison.Ordinal));
        Assert.DoesNotContain(ids, id => id.EndsWith(":3", StringComparison.Ordinal));
        Assert.DoesNotContain(ids, id => id.EndsWith(":4", StringComparison.Ordinal));
    }

    private async Task InsertAsync(AiKnowledgeChunk chunk)
    {
        await _database.Fsql.Insert(chunk).ExecuteAffrowsAsync();
    }

    private static AiKnowledgeChunk Chunk(int id, int chunkNo, string content, byte[] vector, string status,
        int generation = 1, string? reasonCode = null, bool isVisible = true)
    {
        var chunk = AiKnowledgeChunk.Create(DocumentId, KnowledgeId, chunkNo, content, content.Length, vector,
            indexGeneration: generation, vectorTargetId: TargetId, isVisible: isVisible,
            vectorStatus: status, vectorReasonCode: reasonCode);
        chunk.Id = id;
        return chunk;
    }

    private static byte[] Floats(params float[] values)
        => System.Runtime.InteropServices.MemoryMarshal.AsBytes(values.AsSpan()).ToArray();

    private static AiVectorTargetSnapshot Target(int dimension)
        => new(TargetId, KnowledgeId, DocumentId, Generation: 1, Attempts: 1, Provider: "Fake",
            Collection: "collection", Dimension: dimension, EmbeddingModelKey: "embedding");
}
