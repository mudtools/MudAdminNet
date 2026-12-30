using System.Globalization;

using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Application.Indexing.Stages;

/// <summary>
/// 单块向量计算的输入项：文本为实际送入模型的向量文本（由切块侧统一解析），
/// <see cref="IsVisible"/> 为 false 的隐藏父行不参与向量化，直接标记为不适用。
/// </summary>
public sealed record IndexVectorInput(string Text, bool IsVisible);

/// <summary>
/// 单次文档向量计算的结果：逐块状态与按原因码聚合的降级统计，供落库与文档诊断共用同一口径。
/// </summary>
public sealed record IndexVectorResult(
    IReadOnlyList<ChunkVectorOutcome> Items,
    IReadOnlyDictionary<string, int> DegradedByReason,
    string? DegradedSummaryText);

/// <summary>
/// 向量计算唯一编排入口：普通索引、digest 复用补齐、OCR 校对发布三条路径都经由本服务，
/// 保证相同输入、相同预算产出完全一致的逐块状态与降级诊断。
/// </summary>
public sealed class IndexVectorComputationService(
    IndexEmbeddingService embeddingService,
    IOptions<AiRagOptions> ragOptions)
{
    /// <summary>
    /// 计算并可选地应用文件名加权。返回结果与 <paramref name="inputs"/> 等长且按下标对齐，
    /// 隐藏父行固定为 <see cref="AiKnowledgeChunkVectorStatus.NotApplicableHidden"/>。
    /// </summary>
    public async Task<IndexVectorResult> ComputeAsync(AiModelCatalogItem model, string modelKey, string fileName,
        int batchSize, EmbeddingBudget? budget, AiUsageContext usage, IReadOnlyList<IndexVectorInput> inputs,
        CancellationToken ct, Func<int, int, CancellationToken, Task>? onBatch = null,
        Action<string>? onNote = null)
    {
        var items = new ChunkVectorOutcome[inputs.Count];
        var visibleIndexes = new List<int>(inputs.Count);
        var visibleTexts = new List<string>(inputs.Count);
        for (var index = 0; index < inputs.Count; index++)
        {
            if (inputs[index].IsVisible)
            {
                visibleIndexes.Add(index);
                visibleTexts.Add(inputs[index].Text);
            }
            else
            {
                items[index] = ChunkVectorOutcome.Empty(index, AiKnowledgeChunkVectorStatus.NotApplicableHidden,
                    null);
            }
        }

        if (visibleTexts.Count > 0)
        {
            var outcomes = await embeddingService.EmbedTextsWithOutcomeAsync(model, modelKey, visibleTexts.ToArray(),
                batchSize, onBatch, ct, usage, budget, onNote);
            outcomes = await ApplyWeightAsync(model, modelKey, fileName, outcomes, batchSize, usage, onNote, ct);
            for (var k = 0; k < visibleIndexes.Count; k++)
            {
                items[visibleIndexes[k]] = outcomes[k] with { ChunkIndex = visibleIndexes[k] };
            }
        }

        var degradedByReason = items
            .Where(item => item.Status is AiKnowledgeChunkVectorStatus.SkippedBlocksBudget
                or AiKnowledgeChunkVectorStatus.SkippedDurationBudget
                or AiKnowledgeChunkVectorStatus.FailedWindow)
            .GroupBy(item => item.ReasonCode ?? item.Status)
            .ToDictionary(group => group.Key, group => group.Count());
        return new IndexVectorResult(items, degradedByReason, BuildSummary(items));
    }

    private async Task<IReadOnlyList<ChunkVectorOutcome>> ApplyWeightAsync(AiModelCatalogItem model, string modelKey,
        string fileName, IReadOnlyList<ChunkVectorOutcome> outcomes, int batchSize, AiUsageContext usage,
        Action<string>? onDegraded, CancellationToken ct)
    {
        var weight = Math.Clamp(ragOptions.Value.FileNameEmbdWeight, 0d, 0.5d);
        if (weight <= 0d)
        {
            return outcomes;
        }

        return await embeddingService.ApplyFileNameWeightAsync(model, modelKey, fileName, outcomes, batchSize, ct,
            usage, onDegraded);
    }

    /// <summary>解析并校验索引用 Embedding 模型卡（与向量计算共用同一模型来源）。</summary>
    public Task<AiModelCatalogItem> ResolveModelAsync(string modelKey, CancellationToken ct)
        => embeddingService.ResolveModelAsync(modelKey, ct);

    /// <summary>
    /// 句向量等原始批量嵌入：与块向量共用缓存、超窗裁剪与预算语义，但<b>不应用文件名加权</b>
    /// （文件名加权只属于块向量口径）。返回结果与 <paramref name="texts"/> 同序。
    /// </summary>
    public Task<IReadOnlyList<ChunkVectorOutcome>> EmbedRawAsync(AiModelCatalogItem model, string modelKey,
        IReadOnlyList<string> texts, int batchSize, Func<int, int, CancellationToken, Task>? onBatch,
        CancellationToken ct, AiUsageContext? usage = null, Action<string>? onNote = null)
        => embeddingService.EmbedTextsWithOutcomeAsync(model, modelKey, texts.ToArray(), batchSize, onBatch, ct,
            usage, budget: null, onDegraded: onNote);

    /// <summary>按状态与原因码生成中文降级摘要，兼容文档级 <c>DegradedReasons</c> 展示口径。</summary>
    private static string? BuildSummary(IReadOnlyList<ChunkVectorOutcome> items)
    {
        var parts = new List<string>(4);
        AppendCount(parts, items, AiKnowledgeChunkVectorStatus.SkippedBlocksBudget,
            $"嵌入块数预算耗尽：{{0}} 块未向量化，降级为关键词检索");
        AppendCount(parts, items, AiKnowledgeChunkVectorStatus.SkippedDurationBudget,
            $"嵌入时长预算耗尽：{{0}} 块未向量化，降级为关键词检索");
        AppendCount(parts, items, AiKnowledgeChunkVectorStatus.FailedWindow,
            $"{{0}} 块超出模型窗口且逐档裁剪失败，已置空向量");
        AppendCount(parts, items, AiKnowledgeChunkVectorStatus.TruncatedEmbedded,
            $"{{0}} 块超出模型窗口，经阶梯裁剪后完成嵌入");

        return parts.Count == 0 ? null : string.Join("；", parts);
    }

    private static void AppendCount(List<string> parts, IReadOnlyList<ChunkVectorOutcome> items, string status,
        string template)
    {
        var count = items.Count(item => item.Status == status);
        if (count > 0)
        {
            parts.Add(string.Format(CultureInfo.InvariantCulture, template, count));
        }
    }
}
