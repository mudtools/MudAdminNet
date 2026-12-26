using System.Text.Json;

using MudAdmin.Modules.AiKnowledge.Application.Chunking;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.AiKnowledge.Application.Chunking.Pipeline;

/// <summary>单条人工切块边界（全文坐标，左闭右开）。</summary>
public readonly record struct AiKnowledgeManualChunkBoundary(int StartPosition, int EndPosition);

/// <summary>
/// 人工切块边界的提交契约：结构解析 + 与 DSL 共用的坐标契约校验 + 物化。
/// <para>
/// 结构严格模式：仅接受 <c>{ "version": 1, "boundaries": [{ "start", "end" }] }</c>，未知字段拒绝；
/// 坐标合法性在索引期结合全文用 <see cref="ChunkCoordinateContract"/> 复验，破坏契约给出可读原因。
/// </para>
/// </summary>
public static class AiKnowledgeManualChunkBoundaries
{
    public const int SupportedVersion = 1;
    public const int MaxBoundaries = 4_000;

    /// <summary>解析并做结构校验；不接触全文（坐标复验留给 <see cref="MaterializeWithAutoFill"/>）。</summary>
    public static IReadOnlyList<AiKnowledgeManualChunkBoundary> Parse(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException exception)
        {
            throw new DomainException($"人工切块边界不是合法 JSON：{exception.Message}");
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw new DomainException("人工切块边界顶层必须是对象");
            }

            foreach (var property in root.EnumerateObject())
            {
                if (property.Name is not ("version" or "boundaries"))
                {
                    throw new DomainException($"人工切块边界出现未声明的字段：{property.Name}");
                }
            }

            var version = ReadOptionalInt(root, "version");
            if (version != SupportedVersion)
            {
                throw new DomainException(
                    $"不支持的人工切块边界版本：{(version is null ? "缺失" : version.Value.ToString(System.Globalization.CultureInfo.InvariantCulture))}");
            }

            if (!root.TryGetProperty("boundaries", out var boundaries) || boundaries.ValueKind != JsonValueKind.Array)
            {
                throw new DomainException("人工切块边界必须包含 boundaries 数组");
            }

            var result = new List<AiKnowledgeManualChunkBoundary>();
            foreach (var item in boundaries.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                {
                    throw new DomainException("人工切块边界项必须是对象");
                }

                foreach (var property in item.EnumerateObject())
                {
                    if (property.Name is not ("start" or "end"))
                    {
                        throw new DomainException($"人工切块边界项出现未声明的字段：{property.Name}");
                    }
                }

                var start = ReadRequiredInt(item, "start");
                if (start < 0)
                {
                    throw new DomainException("人工切块边界的 start 必须是非负整数");
                }

                var end = ReadRequiredInt(item, "end");
                if (end <= start)
                {
                    throw new DomainException($"人工切块边界 [{start}] 的 end 必须大于 start");
                }

                result.Add(new AiKnowledgeManualChunkBoundary(start, end));
            }

            if (result.Count > MaxBoundaries)
            {
                throw new DomainException($"人工切块边界数量超过上限 {MaxBoundaries}");
            }

            return result;
        }
    }

    /// <summary>
    /// 人工边界 + 未覆盖区间的自动补块：人工边界优先，边界之间的空隙交给递归策略按原文坐标切片，
    /// 最终合并为一份单调、无重叠的分段清单（同一文档混排人工/自动块时 chunk_no 由索引侧顺序分配，天然唯一）。
    /// </summary>
    public static IReadOnlyList<TextChunk> MaterializeWithAutoFill(string fullText,
        IReadOnlyList<AiKnowledgeManualChunkBoundary> boundaries, ChunkingOptions options)
    {
        if (string.IsNullOrWhiteSpace(fullText))
        {
            throw new DomainException("文档未包含可索引文本");
        }

        var result = new List<TextChunk>();
        var cursor = 0;
        foreach (var boundary in boundaries.OrderBy(item => item.StartPosition))
        {
            if (boundary.StartPosition < cursor)
            {
                throw new DomainException(
                    $"人工切块边界 [{boundary.StartPosition}, {boundary.EndPosition}) 与前一边界重叠或未按文档顺序提交");
            }
            if (boundary.EndPosition > fullText.Length)
            {
                throw new DomainException(
                    $"人工切块边界 [{boundary.StartPosition}, {boundary.EndPosition}) 超出正文长度 {fullText.Length}");
            }

            AppendAutoFill(result, fullText, cursor, boundary.StartPosition, options);
            var body = fullText[boundary.StartPosition..boundary.EndPosition];
            if (!string.IsNullOrWhiteSpace(body))
            {
                result.Add(new TextChunk
                {
                    Text = body,
                    PrefixText = string.Empty,
                    ChunkIndex = 0,
                    StartPosition = boundary.StartPosition,
                    EndPosition = boundary.EndPosition,
                    SourceKind = AiKnowledgeChunk.SourceKindManual
                });
            }

            cursor = boundary.EndPosition;
        }

        AppendAutoFill(result, fullText, cursor, fullText.Length, options);
        var ordered = result.OrderBy(chunk => chunk.StartPosition).ToArray();
        for (var index = 0; index < ordered.Length; index++)
        {
            ordered[index] = ordered[index] with { ChunkIndex = index };
        }

        ChunkCoordinateContract.Verify(fullText, ordered);
        return ordered;
    }

    private static int? ReadOptionalInt(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) ? ReadRequiredInt(element, name) : null;

    private static int ReadRequiredInt(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Number
            || !value.TryGetInt32(out var parsed))
        {
            throw new DomainException($"人工切块边界的 {name} 必须是整数");
        }

        return parsed;
    }

    private static void AppendAutoFill(List<TextChunk> target, string fullText, int start, int end,
        ChunkingOptions options)
    {
        if (end <= start)
        {
            return;
        }

        var gap = fullText[start..end];
        foreach (var chunk in new RecursiveChunkingStrategy().Chunk(gap, options))
        {
            target.Add(chunk with
            {
                StartPosition = start + chunk.StartPosition,
                EndPosition = start + chunk.EndPosition,
                SourceKind = AiKnowledgeChunk.SourceKindAuto
            });
        }
    }
}
