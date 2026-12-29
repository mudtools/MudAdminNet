using MudAdmin.Api.Contracts.Documents;

namespace MudAdmin.Modules.AiKnowledge.Application.Indexing.Stages;

/// <summary>
/// 外部解析器兜底实现：执行端未装配 MinerU/Docling 适配器时注册，
/// 始终判为未配置，由索引准备阶段按本地档降级，避免解析端口缺注入。
/// </summary>
public sealed class NullExternalDocumentParser : IExternalDocumentParser
{
    public bool IsConfigured(string profile) => false;

    public Task<DocumentTextResult> ParseAsync(ExternalDocumentParseRequest request,
        CancellationToken ct = default)
        => Task.FromResult(DocumentTextResult.Fail("执行端未装配外部解析器"));
}
