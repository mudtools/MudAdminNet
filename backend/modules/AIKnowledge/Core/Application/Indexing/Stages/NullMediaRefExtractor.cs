using MudAdmin.Api.Contracts.Documents;

namespace MudAdmin.Modules.AiKnowledge.Application.Indexing.Stages;

/// <summary>
/// 多模态引用端口兜底实现：执行端未装配文档适配器时注册，
/// 始终返回空引用，避免索引链路缺注入；装配后由宿主组合根覆盖。
/// </summary>
public sealed class NullMediaRefExtractor : IMediaRefExtractor
{
    public Task<DocumentMediaRefResult> ExtractAsync(DocumentMediaRefRequest request,
        CancellationToken ct = default)
        => Task.FromResult(new DocumentMediaRefResult([], null));
}
