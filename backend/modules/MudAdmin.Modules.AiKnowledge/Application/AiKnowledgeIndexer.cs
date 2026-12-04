using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Mediator;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Modules.AiKnowledge.Application.Chunking;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;
using AiKnowledgeRow = MudAdmin.Modules.AiKnowledge.Domain.AiKnowledge;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Application;

public sealed partial class AiKnowledgeIndexer(
    IAiKnowledgeRepository repository,
    IStoredFileReader fileReader,
    IDocumentTextExtractor textExtractor,
    IEmbeddingClient embeddingClient,
    IAiModelCatalog modelCatalog,
    IMediator mediator,
    IIdGenerator idGenerator,
    KnowledgeChunker chunker,
    IOptions<AiRagOptions> ragOptions,
    IOptions<AiVectorStoreOptions> vectorOptions,
    ILogger<AiKnowledgeIndexer> logger)
{
    public async Task<bool> IndexAsync(long documentId, CancellationToken ct = default)
    {
        var document = await repository.GetDocumentAsync(documentId, ct);
        if (document is null)
        {
            return false;
        }
        var knowledge = await repository.GetAsync(document.KnowledgeId, ct);
        if (knowledge is null || knowledge.Status != AiKnowledgeStatus.Enabled)
        {
            return false;
        }
        var lease = await mediator.Send(new ClaimAiKnowledgeDocumentCommand(documentId), ct);
        if (lease is null)
        {
            return false;
        }
        try
        {
            var model = await modelCatalog.FindAsync(knowledge.EmbeddingModelKey, ct)
                         ?? throw new ServiceException("Embedding 模型不存在");
            if (!model.Enabled || model.Dimension is not > 0)
            {
                throw new ServiceException("Embedding 模型未启用或维度无效");
            }
            var stored = await fileReader.ReadAsync(lease.OssId, ct)
                         ?? throw new ServiceException("知识文档原文件不存在");
            var limits = ragOptions.Value;
            if (stored.Content.Length > limits.MaxDocumentBytes || stored.Content.Length == 0)
            {
                throw new ServiceException("知识文档为空或超过索引大小上限");
            }
            var extracted = await textExtractor.ExtractAsync(stored.Content, lease.FileName,
                new DocumentExtractionLimits(limits.MaxDocumentChars, limits.MaxPdfPages), ct);
            if (!extracted.Success || extracted.Truncated || extracted.IsScanned)
            {
                throw new ServiceException(extracted.Error ?? "知识文档无法抽取有效文本");
            }
            var textChunks = chunker.ChunkForIndex(extracted.Sections, extracted.Text);
            var texts = textChunks.Select(chunk => chunk.Text).ToArray();
            var vectors = new List<ReadOnlyMemory<float>>(texts.Length);
            var batchSize = Math.Clamp(limits.IndexBatchSize, 1, 100);
            for (var offset = 0; offset < texts.Length; offset += batchSize)
            {
                var batch = texts.Skip(offset).Take(batchSize).ToArray();
                var embedded = await embeddingClient.EmbedAsync(knowledge.EmbeddingModelKey, batch, ct);
                if (embedded.Dimension != model.Dimension || embedded.Vectors.Count != batch.Length
                    || embedded.Vectors.Any(vector => vector.Length != model.Dimension))
                {
                    throw new ServiceException("Embedding 返回数量或维度与模型配置不一致");
                }
                vectors.AddRange(embedded.Vectors);
            }
            var chunks = textChunks.Select((chunk, index) => new AiKnowledgeIndexChunk(index + 1, chunk.Text,
                KnowledgeTokenizer.Count(limits.ChunkTokenizerModel, chunk.Text), vectors[index],
                chunk.StartPosition, chunk.EndPosition, chunk.Heading, chunk.Page, chunk.ParentText)).ToArray();
            var collection = $"{vectorOptions.Value.CollectionPrefix.TrimEnd('_')}_knowledge_{knowledge.Id}";
            var target = new AiVectorTargetSnapshot(idGenerator.NextId(), knowledge.Id, lease.DocumentId,
                lease.Generation, lease.Attempts, vectorOptions.Value.Provider, collection,
                model.Dimension.Value, knowledge.EmbeddingModelKey);
            if (string.Equals(target.Provider, AiVectorStoreOptions.BuiltIn, StringComparison.OrdinalIgnoreCase))
            {
                return await mediator.Send(new CompleteAiKnowledgeDocumentCommand(lease, chunks, target), ct);
            }
            await mediator.Send(new PrepareExternalAiKnowledgeDocumentCommand(lease, chunks, target), ct);
            return true;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (ConcurrencyConflictException)
        {
            return false;
        }
        catch (Exception ex)
        {
            var message = ex is ServiceException ? ex.Message : "知识文档索引失败，请检查文件、模型或向量存储";
            await mediator.Send(new FailAiKnowledgeDocumentCommand(lease, message), ct);
            Log.IndexFailed(logger, lease.DocumentId, lease.Generation, ex);
            return false;
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "知识文档索引失败：documentId={DocumentId} generation={Generation}")]
        public static partial void IndexFailed(ILogger logger, long documentId, int generation, Exception exception);
    }
}
