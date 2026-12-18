using Microsoft.Extensions.Options;

using NSubstitute;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Application.AccessControl;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Application.Retrieval;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Options;
using AiKnowledgeRow = MudAdmin.Modules.AiKnowledge.Domain.AiKnowledge;

using MudAdmin.Modules.AiKnowledge.Tests.Testing;

namespace MudAdmin.Modules.AiKnowledge.Tests.Retrieval.Stages;

public sealed class RetrievalRunIsolationTests
{
    private const long KnowledgeId = 100;
    private const long DocumentId = 200;
    private const string ModelKey = "embedding";
    private const string Collection = "collection";
    private static readonly string[] QuestionOneTexts = ["问题一"];
    private static readonly string[] QuestionTwoTexts = ["问题二"];

    [Fact]
    public async Task 并发检索与预览共用管线时摘要与结果不应串()
    {
        using var db = new TestSqliteDatabase("retrieval_isolation");
        var row = AiKnowledgeRow.Create("测试知识库", null, ModelKey, 7, $"T{Guid.NewGuid():N}");
        row.Id = KnowledgeId;
        await db.Fsql.Insert(row).ExecuteAffrowsAsync();
        var currentUser = new FixedAiUser(7);
        var guard = AiKnowledgeAccessGuardFactory.Create(db.Fsql, currentUser);
        var readStore = Substitute.For<IAiKnowledgeRetrievalReadStore>();
        readStore.ListRetrievalSettingsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns([]);
        readStore.ListRetrievalTargetsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns([new AiKnowledgeRetrievalTarget(KnowledgeId, DocumentId, 1,
                new AiVectorTargetSnapshot(400, KnowledgeId, DocumentId, 1, 1, AiVectorStoreOptions.BuiltIn,
                    Collection, 2, ModelKey))]);
        readStore.ListReadyCitationRowsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var ids = call.ArgAt<IReadOnlyCollection<long>>(0);
                var rows = ids.Select(id => new AiKnowledgeCitationRow(id, KnowledgeId, DocumentId, (int)(id - 299),
                    $"答案-{(id == 300 ? "问题一" : "问题二")}", "文件.txt", "DOC-1", "测试知识库", 3, 0, 3,
                    null, null, null)).ToArray();
                return Task.FromResult<IReadOnlyList<AiKnowledgeCitationRow>>(rows);
            });
        readStore.ListChunkVectorsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyDictionary<long, ReadOnlyMemory<float>>>(
                new Dictionary<long, ReadOnlyMemory<float>>()));
        var catalog = Substitute.For<IAiKnowledgeCatalog>();
        catalog.GetHealthAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiKnowledgeHealth>>([]));
        var models = Substitute.For<IAiModelCatalog>();
        models.ListAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns([new AiModelCatalogItem(1, ModelKey, ModelKey, AiModelTypes.Embedding, false, true, 60, 2)]);
        var embedding = new ScriptedEmbeddingClient();
        var resolver = Substitute.For<IAiVectorStoreResolver>();
        resolver.ResolveAsync(Arg.Any<AiVectorTargetSnapshot>(), Arg.Any<CancellationToken>())
            .Returns(new ScriptedVectorStore());
        var options = Options.Create(new AiRagOptions
        {
            HybridSearchEnabled = false,
            RerankEnabled = false,
            EnableRedundancyFilter = false,
            EnableMmr = false,
            EnableLostInMiddle = false,
            MaxContextTokens = 0
        });
        var pipeline = AiKnowledgeComposition.CreateRetrievalPipeline(readStore,
            Substitute.For<IAiKnowledgeKeywordSearch>(), catalog, models, embedding,
            Substitute.For<IRerankClient>(), resolver, guard, options);
        var previewer = new AiKnowledgePreviewer(pipeline, new AiKnowledgePreviewMapper(readStore), currentUser);
        var retriever = new AiKnowledgeRetriever(pipeline);

        var previewTask = previewer.PreviewAsync(new MudAdmin.Modules.AiKnowledge.Dtos.AiKnowledgePreviewBo
        {
            KnowledgeIds = [KnowledgeId],
            Query = "问题一",
            TopK = 5,
            Threshold = 0,
            IncludeTrace = true
        }, CancellationToken.None);
        var retrieveTask = retriever.RetrieveAsync(new AiKnowledgeRetrievalRequest(7, 100, 200, "问题二",
            [KnowledgeId], new AiAgentKnowledgeConfig(Threshold: 0), 12_000), CancellationToken.None);
        await Task.WhenAll(previewTask, retrieveTask);

        var preview = await previewTask;
        var retrieval = await retrieveTask;
        Assert.NotNull(preview.Trace);
        var item = Assert.Single(preview.Items);
        Assert.Equal(300, item.ChunkId);
        Assert.Equal("答案-问题一", item.Snippet);
        var citation = Assert.Single(retrieval.Citations);
        Assert.Equal(301, citation.ChunkId);
        Assert.Equal("答案-问题二", citation.Snippet);
        Assert.Contains(embedding.Inputs, inputs => inputs.SequenceEqual(QuestionOneTexts));
        Assert.Contains(embedding.Inputs, inputs => inputs.SequenceEqual(QuestionTwoTexts));
    }

    private sealed class ScriptedEmbeddingClient : IEmbeddingClient
    {
        public List<IReadOnlyList<string>> Inputs { get; } = [];

        public async Task<AiEmbeddingResult> EmbedAsync(string modelKey, IReadOnlyList<string> inputs,
            AiUsageContext? usage = null, CancellationToken ct = default)
        {
            lock (Inputs)
            {
                Inputs.Add(inputs.ToArray());
            }
            await Task.Delay(10, ct);
            var vector = inputs[0] == "问题一"
                ? (ReadOnlyMemory<float>)new float[] { 1, 0 }
                : new float[] { 0, 1 };
            return new AiEmbeddingResult(modelKey, 2, [vector]);
        }
    }

    private sealed class ScriptedVectorStore : IVectorStore
    {
        public string Provider => AiVectorStoreOptions.BuiltIn;

        public Task EnsureCollectionAsync(AiVectorCollectionSpec collection, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task UpsertAsync(string collection, IReadOnlyList<AiVectorRecord> records, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task DeleteAsync(string collection, IReadOnlyList<string> ids, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task DeleteByFilterAsync(string collection, AiVectorFilter filter, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task<IReadOnlyList<AiVectorMatch>> SearchAsync(string collection, ReadOnlyMemory<float> query,
            int topK, AiVectorFilter filter, CancellationToken ct = default)
        {
            var chunkId = query.Span[0] == 1f ? 300L : 301L;
            IReadOnlyList<AiVectorMatch> matches =
                [new AiVectorMatch(chunkId.ToString(System.Globalization.CultureInfo.InvariantCulture), KnowledgeId,
                    DocumentId, chunkId, 0.9)];
            return Task.FromResult(matches);
        }

        public Task<bool> IsHealthyAsync(CancellationToken ct = default) => Task.FromResult(true);
    }
}
