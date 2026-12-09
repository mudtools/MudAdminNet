using MudAdmin.Modules.AiKnowledge.Dtos;

namespace MudAdmin.Modules.AiKnowledge.Application.Retrieval;

/// <summary>召回测试：与运行时共用检索管线与 ReadBit 可见性过滤。</summary>
public interface IAiKnowledgePreviewer
{
    Task<AiKnowledgePreviewVo> PreviewAsync(AiKnowledgePreviewBo request, CancellationToken ct = default);
}
