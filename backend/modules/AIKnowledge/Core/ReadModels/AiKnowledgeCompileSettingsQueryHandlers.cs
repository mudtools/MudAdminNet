using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiKnowledge.Application.AccessControl;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Application.Queries;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.ReadModels;

/// <summary>编译设置读取：图谱/本体/Claim 开关返回解析后的有效值（库级覆盖 &gt; 全局默认）。</summary>
public sealed class GetAiKnowledgeCompileSettingsQueryHandler(
    IAiKnowledgeStore store,
    IAiKnowledgeAccessGuard accessGuard,
    IOptions<AiRagOptions> ragOptions)
    : IQueryHandler<GetAiKnowledgeCompileSettingsQuery, AiKnowledgeCompileSettingsVo>
{
    public async ValueTask<AiKnowledgeCompileSettingsVo> Handle(GetAiKnowledgeCompileSettingsQuery query,
        CancellationToken cancellationToken)
    {
        await accessGuard.EnsureAsync(query.KnowledgeId, AiKnowledgeResourceAccess.QueryBit, cancellationToken);
        var compile = ragOptions.Value.Compile;
        var knowledge = await store.GetAsync(query.KnowledgeId, cancellationToken);
        return new AiKnowledgeCompileSettingsVo(query.KnowledgeId,
            knowledge?.GraphEnabled ?? compile.GraphEnabled,
            knowledge?.OntologyEnabled ?? compile.OntologyEnabled,
            knowledge?.Version ?? 1,
            knowledge?.ClaimsEnabled ?? compile.Claims.Enabled,
            knowledge?.CompileEnabled ?? compile.Enabled,
            knowledge?.CompileEnabled is not null,
            knowledge?.GraphEnabled is not null,
            knowledge?.OntologyEnabled is not null,
            knowledge?.ClaimsEnabled is not null,
            compile.Enabled,
            compile.GraphEnabled,
            compile.OntologyEnabled,
            compile.Claims.Enabled);
    }
}

/// <summary>编译健康读取：库级有效开关三元参数交给队列端口汇总，避免读模型重复实现口径。</summary>
public sealed class GetAiKnowledgeCompileHealthQueryHandler(
    IAiKnowledgeStore store,
    IAiKnowledgeCompileQueueStore queueStore,
    IAiKnowledgeAccessGuard accessGuard,
    IOptions<AiRagOptions> ragOptions)
    : IQueryHandler<GetAiKnowledgeCompileHealthQuery, AiKnowledgeCompileHealthVo>
{
    public async ValueTask<AiKnowledgeCompileHealthVo> Handle(GetAiKnowledgeCompileHealthQuery query,
        CancellationToken cancellationToken)
    {
        await accessGuard.EnsureAsync(query.KnowledgeId, AiKnowledgeResourceAccess.QueryBit, cancellationToken);
        var compile = ragOptions.Value.Compile;
        var knowledge = await store.GetAsync(query.KnowledgeId, cancellationToken);
        var compileOverridden = knowledge?.CompileEnabled is not null;
        return await queueStore.LoadHealthAsync(query.KnowledgeId, query.DocumentId,
            knowledge?.CompileEnabled ?? compile.Enabled, compile.Enabled, compileOverridden, cancellationToken);
    }
}

/// <summary>图谱摘要读取：产物规模、就绪概况与抽取降级计数（运维最小面）。</summary>
public sealed class GetAiKnowledgeGraphSummaryQueryHandler(
    IAiKnowledgeStore store,
    IAiKnowledgeGraphQueryStore graphStore,
    IAiKnowledgeAccessGuard accessGuard,
    IOptions<AiRagOptions> ragOptions)
    : IQueryHandler<GetAiKnowledgeGraphSummaryQuery, AiKnowledgeGraphSummaryVo>
{
    public async ValueTask<AiKnowledgeGraphSummaryVo> Handle(GetAiKnowledgeGraphSummaryQuery query,
        CancellationToken cancellationToken)
    {
        await accessGuard.EnsureAsync(query.KnowledgeId, AiKnowledgeResourceAccess.QueryBit, cancellationToken);
        var knowledge = await store.GetAsync(query.KnowledgeId, cancellationToken);
        return await graphStore.LoadSummaryAsync(query.KnowledgeId,
            knowledge?.GraphEnabled ?? ragOptions.Value.Compile.GraphEnabled,
            knowledge?.OntologyEnabled ?? ragOptions.Value.Compile.OntologyEnabled, cancellationToken);
    }
}

/// <summary>编译产物读取：结构树 / 页索引 / Wiki 三分区聚合，触顶截断并标记。</summary>
public sealed class GetAiKnowledgeCompileArtifactsQueryHandler(
    IAiKnowledgeCompileStore compileStore,
    IAiKnowledgeDocumentStore documentStore,
    IAiKnowledgeCompileArtifactReader artifactReader,
    IAiKnowledgeAccessGuard accessGuard)
    : IQueryHandler<GetAiKnowledgeCompileArtifactsQuery, AiKnowledgeCompileArtifactsVo>
{
    private const int MaxStructureNodes = 500;
    private const int MaxPages = 200;
    private const int MaxWikiEntries = 100;

    public async ValueTask<AiKnowledgeCompileArtifactsVo> Handle(GetAiKnowledgeCompileArtifactsQuery query,
        CancellationToken cancellationToken)
    {
        await accessGuard.EnsureAsync(query.KnowledgeId, AiKnowledgeResourceAccess.QueryBit, cancellationToken);
        var state = await compileStore.LoadStateAsync(query.KnowledgeId, query.DocumentId, cancellationToken);
        var document = await documentStore.GetDocumentAsync(query.DocumentId, cancellationToken);
        var targetGeneration = document?.IndexGeneration ?? state?.TargetIndexGeneration ?? 0;
        var stale = state is { ArtifactIndexGeneration: > 0 }
                   && state.ArtifactIndexGeneration != targetGeneration;
        var targetReady = document is not null && state?.IsTargetReady(document.IndexGeneration) == true;
        var nodes = await artifactReader.LoadTreeAsync(query.KnowledgeId, query.DocumentId, cancellationToken);
        var pages = await artifactReader.LoadPagesAsync(query.KnowledgeId, query.DocumentId, cancellationToken);
        var wiki = await artifactReader.LoadWikiAsync(query.KnowledgeId, query.DocumentId, cancellationToken);
        var truncated = nodes.Count > MaxStructureNodes || pages.Count > MaxPages || wiki.Count > MaxWikiEntries;
        return new AiKnowledgeCompileArtifactsVo(
            query.DocumentId,
            state?.Status ?? AiKnowledgeCompileStatus.Pending,
            state?.GetArtifactCounts(),
            [.. nodes.Take(MaxStructureNodes).Select(node => new AiKnowledgeCompileStructureNodeVo(
                node.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
                node.ParentId?.ToString(System.Globalization.CultureInfo.InvariantCulture), node.NodeType, node.Title,
                node.Level, node.OrderNo, node.Path, node.PageNo, node.Summary, node.TreeKind))],
            [.. pages.Take(MaxPages).Select(page => new AiKnowledgeCompilePageIndexVo(
                page.PageNo, page.Title, page.Summary))],
            [.. wiki.Take(MaxWikiEntries).Select(entry => new AiKnowledgeCompileWikiVo(
                entry.Scope, entry.RefId.ToString(System.Globalization.CultureInfo.InvariantCulture), entry.Title,
                entry.Summary, entry.GetKeywords()))],
            truncated,
            state?.ArtifactDigest,
            state?.ArtifactIndexGeneration ?? 0,
            stale,
            targetReady);
    }
}
