using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Application.AccessControl;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Application.Queries;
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
        var knowledge = await store.GetAsync(query.KnowledgeId, cancellationToken);
        return new AiKnowledgeCompileSettingsVo(query.KnowledgeId,
            knowledge?.GraphEnabled ?? ragOptions.Value.Compile.GraphEnabled,
            knowledge?.OntologyEnabled ?? ragOptions.Value.Compile.OntologyEnabled,
            knowledge?.Version ?? 1,
            knowledge?.ClaimsEnabled ?? ragOptions.Value.Compile.Claims.Enabled);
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
