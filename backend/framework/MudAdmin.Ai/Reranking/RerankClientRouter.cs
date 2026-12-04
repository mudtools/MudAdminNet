using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Ai.Reranking;

/// <summary>
/// 重排客户端路由：模型标识命中本地 ONNX 约定键时走 <see cref="OnnxRerankClient"/>，
/// 其余仍走远程 OpenAI 兼容 <c>/rerank</c> 的 <see cref="OpenAiRerankClient"/>。
/// </summary>
public sealed class RerankClientRouter(
    OnnxRerankClient onnxRerankClient,
    OpenAiRerankClient remoteRerankClient,
    IOptions<AiOptions> options) : IRerankClient
{
    public Task<AiRerankResult> RerankAsync(string modelKey, string query, IReadOnlyList<string> documents,
        int topN, CancellationToken ct = default)
    {
        return ShouldUseLocal(modelKey, options.Value.Rag)
            ? onnxRerankClient.RerankAsync(modelKey, query, documents, topN, ct)
            : remoteRerankClient.RerankAsync(modelKey, query, documents, topN, ct);
    }

    /// <summary>是否路由到本地 ONNX 重排：开关开启且模型标识与约定键一致（大小写不敏感）。</summary>
    public static bool ShouldUseLocal(string? modelKey, AiRagOptions rag)
        => rag.OnnxRerankEnabled
           && !string.IsNullOrWhiteSpace(modelKey)
           && string.Equals(modelKey.Trim(), rag.OnnxRerankModelKey.Trim(), StringComparison.OrdinalIgnoreCase);
}
