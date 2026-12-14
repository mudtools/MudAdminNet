using FreeSql;

using NSubstitute;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Infrastructure.Abstractions.Persistence.ResourceAuthorization;
using MudAdmin.Modules.AiKnowledge.Application.Queries;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.Modules.AiKnowledge.Dtos;
using MudAdmin.Modules.AiKnowledge.Persistence;
using MudAdmin.Modules.AiKnowledge.ReadModels;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.SharedKernel.Domain;
using AiKnowledgeRow = MudAdmin.Modules.AiKnowledge.Domain.AiKnowledge;

using MudAdmin.Modules.AiKnowledge.Tests.Testing;
namespace MudAdmin.Modules.AiKnowledge.Tests.Queries;

/// <summary>
/// 业务端目录/文档分页与智能体摘要裁剪：
/// 默认页大小、上限、总数、按客户端域过滤不可见智能体、按名称 + 智能体 ID 稳定排序。
/// </summary>
public sealed class AiKnowledgeCatalogQueryTests : IDisposable
{
    private const long OwnerId = 7;

    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_ai_catalog_{Guid.NewGuid():N}.db");
    private readonly IFreeSql _fsql;

    public AiKnowledgeCatalogQueryTests()
    {
        File.Copy(SqliteSchemaTemplate.Get(GetType().FullName, fsql =>
        {
            new AiKnowledgeEntityMappings().Apply(fsql);
            fsql.CodeFirst.SyncStructure<AiKnowledgeRow>();
            fsql.CodeFirst.SyncStructure<AiKnowledgeDocument>();
            fsql.CodeFirst.SyncStructure<ResourceGrant>();
        }), _dbPath, overwrite: true);
        _fsql = new FreeSqlBuilder().UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
            .UseAutoSyncStructure(false).Build();
        new AiKnowledgeEntityMappings().Apply(_fsql);
    }

    public void Dispose()
    {
        _fsql.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { File.Delete(_dbPath); } catch (IOException) { }
    }

    [Fact]
    public async Task 目录应默认返回二十条并给出总数()
    {
        await SeedKnowledgeAsync(30);

        var page = await HandleAsync(new PageQuery());

        Assert.Equal(20, page.Rows.Count);
        Assert.Equal(30, page.Total);
    }

    [Fact]
    public async Task 目录页大小应受上限约束()
    {
        await SeedKnowledgeAsync(150);

        var page = await HandleAsync(new PageQuery { PageSize = 500 });

        Assert.Equal(100, page.Rows.Count);
        Assert.Equal(150, page.Total);
    }

    [Fact]
    public async Task 文档应默认返回五十条并给出总数()
    {
        var knowledgeId = await SeedKnowledgeAsync(1);
        await SeedDocumentsAsync(knowledgeId, 60);

        var knowledge = await _fsql.Select<AiKnowledgeRow>().FirstAsync();
        var repository = Substitute.For<Application.Ports.IAiKnowledgeRepository>();
        repository.GetAsync(knowledgeId, Arg.Any<CancellationToken>()).Returns(knowledge);
        var handler = new GetAiKnowledgeCatalogDocumentsQueryHandler(_fsql,
            repository, AiKnowledgeAccessGuardFactory.Create(_fsql, new FixedAiUser(OwnerId)),
            Substitute.For<IDocumentDownloadAccessReader>());
        var page = await handler.Handle(new GetAiKnowledgeCatalogDocumentsQuery(knowledgeId, new PageQuery()),
            CancellationToken.None);

        Assert.Equal(50, page.Rows.Count);
        Assert.Equal(60, page.Total);
    }

    [Fact]
    public async Task 智能体摘要应裁剪不可见端并按名称与标识稳定排序()
    {
        var knowledgeId = await SeedKnowledgeAsync(1);
        var store = Substitute.For<IAiAgentKnowledgeStore>();
        store.GetReferenceSummariesAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<long, AiKnowledgeReferenceSummary>
            {
                [knowledgeId] = new(knowledgeId, 0, 3, 0,
                    [
                        new AiAgentVersionReference(2, "b-agent", "同名助手", 200, 1, "Published"),
                        new AiAgentVersionReference(1, "a-agent", "同名助手", 100, 1, "Published"),
                        new AiAgentVersionReference(3, "c-agent", "管理端助手", 300, 1, "Published")
                    ], [], [])
            });
        var runtimeReader = Substitute.For<IAiAgentRuntimeReader>();
        runtimeReader.ListPublishedAsync(Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns([PublishedAgent(1), PublishedAgent(2)]);
        var clientDomain = Substitute.For<ICurrentClientDomain>();
        clientDomain.GetDomainAsync(Arg.Any<CancellationToken>()).Returns("biz");
        var directory = new AiKnowledgeCatalogAgentDirectory(store, runtimeReader, clientDomain);

        var agents = await directory.ResolveAsync([knowledgeId], CancellationToken.None);

        var ids = agents[knowledgeId].Select(agent => agent.AgentId).ToArray();
        Assert.Equal([1, 2], ids);
    }

    private async Task<PageResult<AiKnowledgeCatalogItemVo>> HandleAsync(PageQuery page)
    {
        var store = Substitute.For<IAiAgentKnowledgeStore>();
        store.GetReferenceSummariesAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<long, AiKnowledgeReferenceSummary>());
        var runtimeReader = Substitute.For<IAiAgentRuntimeReader>();
        runtimeReader.ListPublishedAsync(Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns([]);
        var clientDomain = Substitute.For<ICurrentClientDomain>();
        clientDomain.GetDomainAsync(Arg.Any<CancellationToken>()).Returns("biz");
        var handler = new GetAiKnowledgeCatalogQueryHandler(_fsql,
            AiKnowledgeAccessGuardFactory.Create(_fsql, new FixedAiUser(OwnerId)),
            new AiKnowledgeCatalogAgentDirectory(store, runtimeReader, clientDomain));
        return await handler.Handle(new GetAiKnowledgeCatalogQuery(page, null), CancellationToken.None);
    }

    private async Task<long> SeedKnowledgeAsync(int count)
    {
        long firstId = 0;
        var rows = Enumerable.Range(1, count).Select(index =>
        {
            var knowledge = AiKnowledgeRow.Create($"知识库{index:D3}", null, "embedding", OwnerId,
                $"T{Guid.NewGuid():N}");
            knowledge.Id = 1000 + index;
            if (index == 1)
            {
                firstId = knowledge.Id;
            }

            return knowledge;
        }).ToArray();
        await _fsql.Insert(rows).ExecuteAffrowsAsync();
        return firstId;
    }

    private async Task SeedDocumentsAsync(long knowledgeId, int count)
    {
        var documents = Enumerable.Range(1, count).Select(index =>
        {
            var document = AiKnowledgeDocument.Create(knowledgeId, 500 + index, $"文件{index}.md", "text/markdown", 10,
                OwnerId, $"T{Guid.NewGuid():N}");
            document.Id = 2000 + index;
            return document;
        }).ToArray();
        await _fsql.Insert(documents).ExecuteAffrowsAsync();
    }

    private static AiPublishedAgent PublishedAgent(long agentId)
        => new(agentId, agentId * 10, $"agent-{agentId}", "助手", null, 1, "hash",
            new AiAgentSnapshot("single", "test-model", new AiAgentPromptSnapshot("p", 1, "prompt"),
                new AiAgentModelParameters(), new AiAgentKnowledgeConfig(), new AiAgentSkillsConfig(),
                new AiAgentOrchestrationConfig(), new AiAgentBasicConfig()), []);
}
