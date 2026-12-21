using System.Runtime.InteropServices;

using Mediator;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using NSubstitute;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Modules.AiKnowledge.Application.Chunking;
using MudAdmin.Modules.AiKnowledge.Application.Commands;
using MudAdmin.Modules.AiKnowledge.Application.Indexing;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Options;
using AiKnowledgeRow = MudAdmin.Modules.AiKnowledge.Domain.AiKnowledge;

using MudAdmin.Modules.AiKnowledge.Tests.Testing;

namespace MudAdmin.Modules.AiKnowledge.Tests.Indexing.Stages;

public sealed class IndexRunIsolationTests
{
    private const long KnowledgeId = 100;
    private const string ModelKey = "embedding";
    private static readonly DateTime Now = new(2026, 12, 16, 8, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task 并发索引两次运行应各自独立不串文档与结果()
    {
        var store = Substitute.For<IAiKnowledgeStore>();
        var documentStore = Substitute.For<IAiKnowledgeDocumentStore>();
        var leaseStore = Substitute.For<IAiKnowledgeIndexLeaseStore>();
        IStoredFileReader fileReader = new YieldingFileReader();
        var extractor = Substitute.For<IDocumentTextExtractor>();
        var embedding = Substitute.For<IEmbeddingClient>();
        var catalog = Substitute.For<IAiModelCatalog>();
        var mediator = Substitute.For<IMediator>();
        var ids = Substitute.For<IIdGenerator>();
        long nextId = 900;
        ids.NextId().Returns(_ => Interlocked.Increment(ref nextId));
        var knowledge = AiKnowledgeRow.Create("测试知识库", null, ModelKey, 1, $"T{Guid.NewGuid():N}");
        knowledge.Id = KnowledgeId;
        AiKnowledgeDocument NewDocument(long id)
        {
            var document = AiKnowledgeDocument.Create(KnowledgeId, id + 100, $"文件{id}.txt", "text/plain", 10,
                1, $"T{Guid.NewGuid():N}");
            document.Id = id;
            return document;
        }

        store.GetAsync(KnowledgeId, Arg.Any<CancellationToken>()).Returns(knowledge);
        documentStore.GetDocumentAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(call => NewDocument(call.Arg<long>()));
        catalog.FindAsync(ModelKey, Arg.Any<CancellationToken>())
            .Returns(new AiModelCatalogItem(1, ModelKey, "Embedding", AiModelTypes.Embedding, false, true, 60, 2));
        extractor.ExtractAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<string>(),
                Arg.Any<DocumentExtractionLimits>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var fileName = call.ArgAt<string>(1);
                return Task.FromResult(DocumentTextResult.Ok($"正文-{fileName}"));
            });
        embedding.EmbedAsync(ModelKey, Arg.Any<IReadOnlyList<string>>(), Arg.Any<AiUsageContext?>(),
                Arg.Any<CancellationToken>())
            .Returns(call => new AiEmbeddingResult(ModelKey, 2,
                call.ArgAt<IReadOnlyList<string>>(1).Select(_ => (ReadOnlyMemory<float>)new float[] { 1, 0 })
                    .ToArray()));
        ValueTaskStub.ReturnsFor(
            () => mediator.Send(Arg.Any<ClaimAiKnowledgeDocumentCommand>(), Arg.Any<CancellationToken>()),
            call =>
            {
                var docId = call.Arg<ClaimAiKnowledgeDocumentCommand>().DocumentId;
                return ValueTask.FromResult<AiKnowledgeIndexLease?>(new AiKnowledgeIndexLease(docId, KnowledgeId,
                    docId + 100, $"文件{docId}.txt", "text/plain", 10, 1, 1, Now.AddMinutes(5), $"run-{docId}"));
            });
        var completed = new List<CompleteAiKnowledgeDocumentCommand>();
        ValueTaskStub.ReturnsFor(
            () => mediator.Send(Arg.Any<CompleteAiKnowledgeDocumentCommand>(), Arg.Any<CancellationToken>()),
            call =>
            {
                lock (completed)
                {
                    completed.Add(call.Arg<CompleteAiKnowledgeDocumentCommand>());
                }
                return ValueTask.FromResult(true);
            });
        var ragOptions = Options.Create(new AiRagOptions
        {
            ChunkTargetChars = 100,
            ChunkOverlapChars = 0,
            EmbeddingBatchSize = 1,
            FileNameEmbdWeight = 0
        });
        var indexer = AiKnowledgeComposition.CreateIndexer(store, documentStore, leaseStore, fileReader, extractor,
            embedding, catalog, mediator, ids, new KnowledgeChunker(ragOptions), ragOptions,
            Options.Create(new AiVectorStoreOptions { Provider = AiVectorStoreOptions.BuiltIn }));

        var results = await Task.WhenAll(indexer.IndexAsync(200), indexer.IndexAsync(201));

        Assert.All(results, Assert.True);
        Assert.Equal(2, completed.Count);
        var first = Assert.Single(completed, command => command.Lease.DocumentId == 200);
        var second = Assert.Single(completed, command => command.Lease.DocumentId == 201);
        Assert.Contains("正文-文件200.txt", Assert.Single(first.Chunks).Content);
        Assert.Contains("正文-文件201.txt", Assert.Single(second.Chunks).Content);
    }

    /// <summary>读取时主动让出调度，确保两次 IndexAsync 在共享阶段类前提下真正交错执行。</summary>
    private sealed class YieldingFileReader : IStoredFileReader
    {
        public async Task<StoredFileContent?> ReadAsync(long ossId, CancellationToken ct = default)
        {
            await Task.Yield();
            return new StoredFileContent(new byte[10], "text/plain", $"文件{ossId - 100}.txt", 1);
        }
    }
}
