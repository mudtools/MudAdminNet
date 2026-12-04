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
            var batchSize = Math.Clamp(limits.IndexBatchSize, 1, 100);
            IReadOnlyList<Chunking.TextChunk> textChunks;
            if (chunker.UsesSemanticStrategy)
            {
                // 语义分块：先对句子取向量（用于断点判定），再按相邻相似度分位切块；
                // 代价是句子与块各 embedding 一次，仅在该策略显式开启时发生。
                var sentences = chunker.SplitSentences(extracted.Text);
                var sentenceVectors = await EmbedTextsAsync(model, knowledge.EmbeddingModelKey,
                    sentences.Select(sentence => sentence.Text).ToArray(), batchSize, ct);
                textChunks = chunker.GroupSemantic(sentences, sentenceVectors);
            }
            else
            {
                textChunks = chunker.ChunkForIndex(extracted.Sections, extracted.Text);
            }

            var texts = textChunks.Select(chunk => chunk.Text).ToArray();
            var vectors = await EmbedTextsAsync(model, knowledge.EmbeddingModelKey, texts, batchSize, ct);
            var chunks = textChunks.Select((chunk, index) =>
            {
                // 上下文预算按“实际送入模型的文本”计量：父子分块喂的是父块正文，
                // 若只算子块 token 会低估约 parent/child 倍，导致 MaxContextTokens 失效。
                var contextText = string.IsNullOrEmpty(chunk.ParentText) ? chunk.Text : chunk.ParentText!;
                return new AiKnowledgeIndexChunk(index + 1, chunk.Text,
                    KnowledgeTokenizer.Count(limits.ChunkTokenizerModel, contextText), vectors[index],
                    chunk.StartPosition, chunk.EndPosition, chunk.Heading, chunk.Page, chunk.ParentText);
            }).ToArray();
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

    /// <summary>按批次把文本向量化并校验数量/维度。</summary>
    private async Task<IReadOnlyList<ReadOnlyMemory<float>>> EmbedTextsAsync(AiModelCatalogItem model,
        string modelKey, IReadOnlyList<string> texts, int batchSize, CancellationToken ct)
    {
        var vectors = new List<ReadOnlyMemory<float>>(texts.Count);
        for (var offset = 0; offset < texts.Count; offset += batchSize)
        {
            var batch = texts.Skip(offset).Take(batchSize).ToArray();
            var embedded = await embeddingClient.EmbedAsync(modelKey, batch, ct);
            if (embedded.Dimension != model.Dimension || embedded.Vectors.Count != batch.Length
                || embedded.Vectors.Any(vector => vector.Length != model.Dimension))
            {
                throw new ServiceException("Embedding 返回数量或维度与模型配置不一致");
            }
            vectors.AddRange(embedded.Vectors);
        }
        return vectors;
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "知识文档索引失败：documentId={DocumentId} generation={Generation}")]
        public static partial void IndexFailed(ILogger logger, long documentId, int generation, Exception exception);
    }
}
