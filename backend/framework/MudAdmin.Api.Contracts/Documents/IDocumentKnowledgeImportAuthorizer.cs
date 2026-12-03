namespace MudAdmin.Api.Contracts.Documents;

/// <summary>
/// 文档中心导入知识库前的目标知识库权限校验端口；由 AI 知识库模块实现。
/// 文档编辑权只代表可操作源文档，不能替代目标知识库的维护授权。
/// </summary>
public interface IDocumentKnowledgeImportAuthorizer
{
    Task EnsureCanImportAsync(IReadOnlyCollection<long> knowledgeIds, CancellationToken ct = default);
}
