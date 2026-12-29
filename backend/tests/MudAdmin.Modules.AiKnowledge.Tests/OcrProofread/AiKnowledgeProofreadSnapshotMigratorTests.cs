using FreeSql;
using Microsoft.Extensions.Logging.Abstractions;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Infrastructure.Abstractions.Persistence;
using MudAdmin.Modules.AiKnowledge.Application.OcrProofread;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.Modules.AiKnowledge.Persistence.Stores;
using MudAdmin.Modules.AiKnowledge.Persistence;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Modules.AiKnowledge.Tests.OcrProofread;

public sealed class AiKnowledgeProofreadSnapshotMigratorTests : IDisposable
{
    private readonly string _dbPath =
        Path.Combine(Path.GetTempPath(), $"mudadmin_ai_migrate_{Guid.NewGuid():N}.db");
    private readonly IFreeSql _fsql;
    private readonly SequentialIdGenerator _idGenerator = new();
    private readonly AiKnowledgeOcrSnapshotStore _snapshotStore;
    private readonly AiKnowledgeOcrCorrectionStore _correctionStore;
    private readonly AiKnowledgeProofreadSnapshotMigrator _migrator;

    public AiKnowledgeProofreadSnapshotMigratorTests()
    {
        File.Copy(SqliteSchemaTemplate.Get(GetType().FullName, fsql =>
        {
            new AiKnowledgeEntityMappings().Apply(fsql);
            fsql.CodeFirst.SyncStructure<AiKnowledgeBase>();
            fsql.CodeFirst.SyncStructure<AiKnowledgeDocument>();
            fsql.CodeFirst.SyncStructure<AiKnowledgeOcrSnapshot>();
            fsql.CodeFirst.SyncStructure<AiKnowledgeOcrCorrection>();
            fsql.CodeFirst.SyncStructure<MudAdmin.Infrastructure.Abstractions.Persistence.ResourceAuthorization.ResourceGrant>();
        }), _dbPath, overwrite: true);
        _fsql = new FreeSqlBuilder().UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
            .UseAutoSyncStructure(false).Build();
        new AiKnowledgeEntityMappings().Apply(_fsql);
        _fsql.GlobalFilter.Apply<LogicalDeleteEntity>("DelFlag", a => a.DelFlag == "0");
        _snapshotStore = new AiKnowledgeOcrSnapshotStore(_fsql, _idGenerator);
        _correctionStore = new AiKnowledgeOcrCorrectionStore(_fsql, _idGenerator);
        _migrator = new AiKnowledgeProofreadSnapshotMigrator(_correctionStore, _snapshotStore,
            NullLogger<AiKnowledgeProofreadSnapshotMigrator>.Instance);
    }

    public void Dispose()
    {
        _fsql.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { File.Delete(_dbPath); } catch (IOException) { }
    }

    [Fact]
    public async Task 重跑换代后应把校对稿对齐到新基线并同步发布载荷指纹()
    {
        var (knowledge, document) = await AddReadyDocumentAsync();
        var oldSnapshot = BuildSnapshot(knowledge.Id, document, "sha-A");
        await _snapshotStore.SaveSnapshotAsync(oldSnapshot, null);
        var published = ProofreadJson.EncodePayload([BuildPage("人工文本")]);
        var correction = CreateCorrection(knowledge.Id, document, oldSnapshot);
        correction.IsActive = true;
        correction.PublishedJson = published;
        correction.PublishedHash = ProofreadJson.ComputePayloadHash(
            ProofreadJson.DecodePayload(published));
        await _fsql.Insert(correction).ExecuteAffrowsAsync();

        // 新机器基线：源文件未变、行结构延续（g0l0），指纹与基线哈希换代。
        var newSnapshot = BuildSnapshot(knowledge.Id, document, "sha-A");
        newSnapshot.BaselineHash = "baseline-hash-new";
        await _snapshotStore.SaveSnapshotAsync(newSnapshot, expectedVersion: 1);
        var effective = ProofreadJson.EncodePayload([BuildPage("人工文本")]);
        var effectiveHash = ProofreadJson.ComputePayloadHash(ProofreadJson.DecodePayload(effective));

        await _migrator.MigrateAsync(document, newSnapshot, effective, effectiveHash);

        var migrated = await _correctionStore.GetCorrectionAsync(document.Id);
        Assert.Equal(newSnapshot.Id, migrated!.SnapshotId);
        Assert.Equal("baseline-hash-new", migrated.BaselineHash);
        Assert.Equal("sha-A", migrated.SourceSha256);
        Assert.Equal(effectiveHash, migrated.PublishedHash);
        Assert.True(migrated.IsActive);
        Assert.Equal("人工文本",
            ProofreadJson.DecodePayload(migrated.PublishedJson!).Single().Items.Single().Text);
        // 无草稿改动时保持空草稿，不得把已发布载荷冒充草稿。
        Assert.Empty(ProofreadJson.DecodePayload(migrated.DraftJson!));
    }

    [Fact]
    public async Task 未发布草稿应随新基线迁移且不被已发布载荷覆盖()
    {
        var (knowledge, document) = await AddReadyDocumentAsync();
        var oldSnapshot = BuildSnapshot(knowledge.Id, document, "sha-A");
        await _snapshotStore.SaveSnapshotAsync(oldSnapshot, null);
        var draft = ProofreadJson.EncodePayload([BuildPage("草稿文本")]);
        var correction = CreateCorrection(knowledge.Id, document, oldSnapshot);
        correction.IsActive = true;
        correction.DraftJson = draft;
        correction.PublishedJson = ProofreadJson.EncodePayload([BuildPage("发布文本")]);
        correction.PublishedHash = ProofreadJson.ComputePayloadHash(
            ProofreadJson.DecodePayload(correction.PublishedJson));
        await _fsql.Insert(correction).ExecuteAffrowsAsync();

        var newSnapshot = BuildSnapshot(knowledge.Id, document, "sha-A");
        await _snapshotStore.SaveSnapshotAsync(newSnapshot, expectedVersion: 1);
        var effective = ProofreadJson.EncodePayload([BuildPage("发布文本")]);
        var versionBefore = correction.Version;

        await _migrator.MigrateAsync(document, newSnapshot, effective,
            ProofreadJson.ComputePayloadHash(ProofreadJson.DecodePayload(effective)));

        var migrated = await _correctionStore.GetCorrectionAsync(document.Id);
        Assert.Equal("草稿文本", ProofreadJson.DecodePayload(migrated!.DraftJson!).Single().Items.Single().Text);
        Assert.Equal("发布文本", ProofreadJson.DecodePayload(migrated.PublishedJson!).Single().Items.Single().Text);
        Assert.Equal(versionBefore + 1, migrated.Version);
    }

    [Fact]
    public async Task 重复迁移应幂等且不递增版本()
    {
        var (knowledge, document) = await AddReadyDocumentAsync();
        var oldSnapshot = BuildSnapshot(knowledge.Id, document, "sha-A");
        await _snapshotStore.SaveSnapshotAsync(oldSnapshot, null);
        var published = ProofreadJson.EncodePayload([BuildPage("人工文本")]);
        var hash = ProofreadJson.ComputePayloadHash(ProofreadJson.DecodePayload(published));
        var correction = CreateCorrection(knowledge.Id, document, oldSnapshot);
        correction.IsActive = true;
        correction.PublishedJson = published;
        correction.PublishedHash = hash;
        await _fsql.Insert(correction).ExecuteAffrowsAsync();
        var newSnapshot = BuildSnapshot(knowledge.Id, document, "sha-A");
        await _snapshotStore.SaveSnapshotAsync(newSnapshot, expectedVersion: 1);

        await _migrator.MigrateAsync(document, newSnapshot, published, hash);
        var versionAfterFirst = (await _correctionStore.GetCorrectionAsync(document.Id))!.Version;
        await _migrator.MigrateAsync(document, newSnapshot, published, hash);
        var versionAfterSecond = (await _correctionStore.GetCorrectionAsync(document.Id))!.Version;

        Assert.Equal(versionAfterFirst, versionAfterSecond);
    }

    [Fact]
    public async Task 无生效载荷或缺少合并结果时不应触碰校对稿()
    {
        var (knowledge, document) = await AddReadyDocumentAsync();
        var snapshot = BuildSnapshot(knowledge.Id, document, "sha-A");
        await _snapshotStore.SaveSnapshotAsync(snapshot, null);
        var correction = CreateCorrection(knowledge.Id, document, snapshot);
        correction.IsActive = false;
        await _fsql.Insert(correction).ExecuteAffrowsAsync();
        var newSnapshot = BuildSnapshot(knowledge.Id, document, "sha-A");
        await _snapshotStore.SaveSnapshotAsync(newSnapshot, expectedVersion: 1);

        await _migrator.MigrateAsync(document, newSnapshot,
            ProofreadJson.EncodePayload([BuildPage("人工文本")]), "hash");
        Assert.Equal(snapshot.Id, (await _correctionStore.GetCorrectionAsync(document.Id))!.SnapshotId);

        correction.IsActive = true;
        await _fsql.Update<AiKnowledgeOcrCorrection>().Set(a => a.IsActive, true)
            .Where(a => a.Id == correction.Id).ExecuteAffrowsAsync();
        await _migrator.MigrateAsync(document, newSnapshot, null, null);
        Assert.Equal(snapshot.Id, (await _correctionStore.GetCorrectionAsync(document.Id))!.SnapshotId);
    }

    private async Task<(AiKnowledgeBase Knowledge, AiKnowledgeDocument Document)> AddReadyDocumentAsync()
    {
        var knowledge = AiKnowledgeBase.Create("迁移测试库", null, "embedding", 1, $"T{Guid.NewGuid():N}");
        knowledge.Id = _idGenerator.NextId();
        knowledge.CreateDept = 100;
        await _fsql.Insert(knowledge).ExecuteAffrowsAsync();
        var document = AiKnowledgeDocument.Create(knowledge.Id, knowledge.Id + 1000, "迁移.txt", "text/plain",
            10, 1, $"T{Guid.NewGuid():N}");
        document.Id = knowledge.Id + 2000;
        await _fsql.Insert(document).ExecuteAffrowsAsync();
        await _fsql.Update<AiKnowledgeDocument>().Set(a => a.Status, AiKnowledgeDocumentStatus.Ready)
            .Where(a => a.Id == document.Id).ExecuteAffrowsAsync();
        return (knowledge, document);
    }

    private AiKnowledgeOcrCorrection CreateCorrection(long knowledgeId, AiKnowledgeDocument document,
        AiKnowledgeOcrSnapshot snapshot)
    {
        var correction = AiKnowledgeOcrCorrection.Create(document.Id, knowledgeId, snapshot.Id,
            snapshot.BaselineHash, snapshot.SourceSha256);
        correction.Id = _idGenerator.NextId();
        correction.Version = 1;
        return correction;
    }

    private static AiKnowledgeOcrProofreadPagePayload BuildPage(string text)
        => new(1, false,
        [
            // Modified=true 与草稿保存规范化结果一致，否则会被合并器当作未改动机器行透传。
            new AiKnowledgeOcrProofreadItem(AiKnowledgeOcrProofreadShape.LineItemType, null, ["g0l0"],
                text, 1, 2, 90, 20, null, "baseline", true, false, null, false)
        ]);

    private static AiKnowledgeOcrSnapshot BuildSnapshot(long knowledgeId, AiKnowledgeDocument document,
        string sourceSha256)
        => AiKnowledgeOcrSnapshot.Create(document.Id, knowledgeId, document.OssId, sourceSha256,
            "local", AiKnowledgeOcrMode.Default, 1, PagesJson, GroupsJson,
            Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                System.Text.Encoding.UTF8.GetBytes(sourceSha256))).ToLowerInvariant(),
            1, 1, sectionPropsJson: SectionPropsJson);

    private const string PagesJson =
        """[{"page":1,"width":100,"height":200}]""";

    private const string GroupsJson =
        """[{"groupIndex":0,"page":1,"sourceKind":"ocr","sectionKind":"paragraph","hasTableHtml":false,"locked":false,"anchorTop":10,"lines":[{"lineId":"g0l0","text":"原文","left":1,"top":2,"right":90,"bottom":20,"score":0.5}]}]""";

    private const string SectionPropsJson =
        """[{"text":"原文","heading":null,"headingLevel":null,"page":1,"html":null,"top":10,"left":1,"confidence":0.5,"kind":"paragraph","regionLabel":null,"semanticDescription":null,"hasTableHtml":false}]""";

    private sealed class SequentialIdGenerator : IIdGenerator
    {
        private long _next = 700_000_000_000_000_000;

        public long NextId() => Interlocked.Increment(ref _next);
    }
}
