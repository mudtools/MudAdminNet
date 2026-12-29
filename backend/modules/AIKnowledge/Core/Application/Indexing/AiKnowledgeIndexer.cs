using MudAdmin.Modules.AiKnowledge.Application.Indexing.Stages;

namespace MudAdmin.Modules.AiKnowledge.Application.Indexing;

public sealed partial class AiKnowledgeIndexer(
    AiKnowledgeIndexingPipeline pipeline,
    IndexCompileStage compileStage)
{
    public async Task<bool> IndexAsync(long documentId, CancellationToken ct = default)
    {
        var context = new AiKnowledgeIndexRunContext(documentId, ct);
        var indexed = await pipeline.IndexAsync(context);
        // 编译是索引完成后的只读旁路：入队不阻塞索引结果，失败不改变返回值。
        if (indexed && context.Knowledge is not null)
        {
            await compileStage.EnqueueAsync(context.Knowledge.Id, documentId, ct);
        }

        return indexed;
    }
}
