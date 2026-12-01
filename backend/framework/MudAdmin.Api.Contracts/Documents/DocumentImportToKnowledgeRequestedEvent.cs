using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Api.Contracts.Documents;

/// <summary>文档中心请求 AiKnowledge 导入指定文档；下游只复用 OSS 引用，不复制文件字节。</summary>
public sealed record DocumentImportToKnowledgeRequestedEvent(
    long DocumentId,
    long OssId,
    string FileName,
    string ContentType,
    long FileSize,
    IReadOnlyList<long> KnowledgeIds,
    long OperatorId) : IIntegrationEvent
{
    public DateTime OccurredOn { get; init; }
}
