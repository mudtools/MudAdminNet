using MudAdmin.Api.Contracts.Documents;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.AiKnowledge.Application.Chunking.Pipeline;

/// <summary>切块管线 DSL 变换算子：对源算子产出执行 filter / merge 确定性后处理，不触碰 IO。</summary>
internal static class AiKnowledgeChunkPipelineTransforms
{
    public static IReadOnlyList<TextChunk> Apply(ChunkPipelineOperator op,
        IReadOnlyList<TextChunk> chunks, ChunkPipelineContext context, ICollection<string>? notes)
    {
        return op switch
        {
            FilterOperator filter => ApplyFilter(filter, chunks, notes),
            MergeOperator merge => ApplyMerge(merge, chunks, context, notes),
            _ => throw new DomainException($"算子 {op.Op} 不能作为变换算子")
        };
    }

    private static List<TextChunk> ApplyFilter(FilterOperator filter, IReadOnlyList<TextChunk> chunks,
        ICollection<string>? notes)
    {
        switch (filter.Mode)
        {
            case "min_len":
            {
                var kept = chunks.Where(chunk => chunk.Text.Length >= filter.MinLen!.Value).ToList();
                if (kept.Count != chunks.Count)
                {
                    notes?.Add($"filter(min_len={filter.MinLen}) 丢弃 {chunks.Count - kept.Count} 个短块");
                }

                return kept;
            }
            case "drop_empty":
            {
                var kept = chunks.Where(chunk => !string.IsNullOrWhiteSpace(chunk.Text)).ToList();
                if (kept.Count != chunks.Count)
                {
                    notes?.Add($"filter(drop_empty) 丢弃 {chunks.Count - kept.Count} 个空块");
                }

                return kept;
            }
            case "drop_duplicates":
            {
                var seen = new HashSet<string>(StringComparer.Ordinal);
                var kept = chunks.Where(chunk => seen.Add(chunk.Text)).ToList();
                if (kept.Count != chunks.Count)
                {
                    notes?.Add($"filter(drop_duplicates) 丢弃 {chunks.Count - kept.Count} 个重复块");
                }

                return kept;
            }
            default:
                throw new DomainException($"未知的 filter 模式：{filter.Mode}");
        }
    }

    private static IReadOnlyList<TextChunk> ApplyMerge(MergeOperator merge, IReadOnlyList<TextChunk> chunks,
        ChunkPipelineContext context, ICollection<string>? notes)
    {
        if (chunks.Count < 2)
        {
            return chunks;
        }

        var target = merge.TargetChars ?? context.Options.TargetChars;
        var merged = new List<TextChunk>();
        foreach (var group in GroupForMerge(merge.Mode, chunks, target))
        {
            if (group.Count == 1)
            {
                merged.Add(group[0]);
                continue;
            }

            var start = group[0].StartPosition;
            var end = group[^1].EndPosition;
            var prefix = group[0].PrefixText;
            var body = context.Text[start..end];
            merged.Add(group[0] with
            {
                Text = prefix.Length == 0 ? body : prefix + body,
                StartPosition = start,
                EndPosition = end,
                IsVisible = group.All(chunk => chunk.IsVisible)
            });
        }

        notes?.Add($"merge({merge.Mode}) 合并 {chunks.Count} 块为 {merged.Count} 块");
        return merged;
    }

    private static List<List<TextChunk>> GroupForMerge(string mode, IReadOnlyList<TextChunk> chunks, int targetChars)
    {
        var groups = new List<List<TextChunk>>();
        var current = new List<TextChunk> { chunks[0] };
        var currentLength = chunks[0].Text.Length;

        for (var index = 1; index < chunks.Count; index++)
        {
            var chunk = chunks[index];
            if (current[0].IsVisible != chunk.IsVisible)
            {
                // 隐藏父行只承载上下文正文，不参与合并，也不允许可见块跨隐藏块合并。
                groups.Add(current);
                current = new List<TextChunk> { chunk };
                currentLength = chunk.Text.Length;
                continue;
            }

            // 父键是合并的硬边界：跨父合并会让合并块挂到单一父键下却覆盖其他父的子块，破坏父子包含契约。
            var sameParent = string.Equals(current[^1].ParentKey, chunk.ParentKey, StringComparison.Ordinal);
            var sameHeading = mode == "by_heading"
                && string.Equals(current[^1].Heading, chunk.Heading, StringComparison.Ordinal)
                && current[^1].HeadingLevel == chunk.HeadingLevel;
            var fitsSize = currentLength + chunk.Text.Length <= targetChars;
            if (sameParent && ((mode == "by_heading" && sameHeading) || (mode == "by_size" && fitsSize)))
            {
                current.Add(chunk);
                currentLength += chunk.Text.Length;
                continue;
            }

            groups.Add(current);
            current = new List<TextChunk> { chunk };
            currentLength = chunk.Text.Length;
        }

        groups.Add(current);
        return groups;
    }
}
