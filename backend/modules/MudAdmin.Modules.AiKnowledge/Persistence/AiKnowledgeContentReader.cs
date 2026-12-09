using FreeSql;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Modules.AiKnowledge.Application.AccessControl;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;

namespace MudAdmin.Modules.AiKnowledge.Persistence;

/// <summary>
/// 知识库内容读取器
/// </summary>
public sealed class AiKnowledgeContentReader(
    IFreeSql fsql,
    IAiKnowledgeRepository repository,
    IAiAgentKnowledgeStore knowledgeStore,
    IAiKnowledgeAccessGuard accessGuard,
    IStoredFileReader storedFileReader,
    IDocumentDownloadAccessReader documentDownloadAccess) : IAiKnowledgeContentReader
{
    public async Task<AiKnowledgeFileContent?> GetForUserAsync(long userId, bool requirePublishedReference,
        long knowledgeId, long documentId, CancellationToken ct = default)
    {
        if (userId <= 0)
        {
            return null;
        }
        // 业务端（biz/app）只允许下载"已被已发布智能体引用"的知识库文档；治理端跳过此约束，
        // 否则管理员无法下载自己新建、尚未被任何智能体引用的知识库中的直传文档。
        if (requirePublishedReference)
        {
            var visibleKnowledgeIds = (await knowledgeStore.ListPublishedKnowledgeIdsAsync(ct)).ToHashSet();
            if (!visibleKnowledgeIds.Contains(knowledgeId))
            {
                return null;
            }
        }
        if (!await accessGuard.CanAccessAsync(knowledgeId, AiKnowledgeResourceAccess.ReadBit, ct))
        {
            return null;
        }
        var knowledge = await repository.GetAsync(knowledgeId, ct);
        if (knowledge is null || knowledge.Status != AiKnowledgeStatus.Enabled)
        {
            return null;
        }
        var document = await fsql.Select<AiKnowledgeDocument>()
            .Where(a => a.Id == documentId && a.KnowledgeId == knowledgeId
                        && a.Status == AiKnowledgeDocumentStatus.Ready).FirstAsync(ct);
        if (document is null)
        {
            return null;
        }
        // 文档中心导入的文档：原文下载额外要求对源文档具备下载权（功能码 + 资源位，与文档中心同权）。
        // 直传文档（SourceDocumentId 为 null）内容归知识库独占，按知识库授权即可。
        if (document.SourceDocumentId is { } sourceDocumentId
            && (await documentDownloadAccess.GetDownloadableIdsAsync([sourceDocumentId], ct)).Count == 0)
        {
            return null;
        }
        var stored = await storedFileReader.ReadAsync(document.OssId, ct);
        return stored is null
            ? null
            : new AiKnowledgeFileContent(document.OssId, document.FileName, document.ContentType,
                new MemoryStream(stored.Content, writable: false));
    }
}
