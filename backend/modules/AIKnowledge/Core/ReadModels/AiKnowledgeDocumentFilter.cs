using FreeSql;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Application.Queries;
using MudAdmin.Modules.AiKnowledge.Domain;

namespace MudAdmin.Modules.AiKnowledge.ReadModels;

/// <summary>
/// 知识文档筛选唯一实现（治理端列表与导出共用）：OnlyFailed 优先，否则关键字 + 状态 + 向量同步状态。
/// 两条路径若各自拼条件，导出与列表会出现"看到的和导出的不一致"。
/// </summary>
internal static class AiKnowledgeDocumentFilter
{
    public static ISelect<AiKnowledgeDocument> Apply(ISelect<AiKnowledgeDocument> select, string? keyword,
        string? status, string? vectorSyncStatus, bool onlyFailed)
    {
        if (onlyFailed)
        {
            return select.Where(a => a.Status == AiKnowledgeDocumentStatus.Failed
                                     || a.VectorSyncStatus == AiKnowledgeVectorSyncStatus.Failed);
        }

        var normalized = AiKnowledgeQueryGuards.NormalizeKeyword(keyword);
        return select
            .WhereIf(normalized is not null, a => a.FileName.Contains(normalized!) || a.Code.Contains(normalized!))
            .WhereIf(!string.IsNullOrWhiteSpace(status), a => a.Status == status)
            .WhereIf(!string.IsNullOrWhiteSpace(vectorSyncStatus), a => a.VectorSyncStatus == vectorSyncStatus);
    }
}
