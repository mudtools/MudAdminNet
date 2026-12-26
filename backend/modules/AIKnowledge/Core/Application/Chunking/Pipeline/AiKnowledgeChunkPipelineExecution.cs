using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using MudAdmin.Modules.AiKnowledge.Application.Chunking;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.AiKnowledge.Application.Chunking.Pipeline;

/// <summary>
/// 生效的切块管线快照：DSL 解释器模型或模板固化策略 + 版本哈希。
/// <para>由索引链路在读取库绑定后构建，作为切块阶段的唯一生效来源。</para>
/// </summary>
public sealed record AiKnowledgeChunkPipelineExecution(
    long PipelineVersionId,
    string Kind,
    string Hash,
    ChunkPipelineDsl? Dsl,
    ChunkPolicy? TemplatePolicy)
{
    /// <summary>模板快照版本号。</summary>
    public const int SupportedSnapshotVersion = 1;

    /// <summary>从模板快照构建执行模型；快照字段严格校验。</summary>
    public static AiKnowledgeChunkPipelineExecution FromTemplate(long pipelineVersionId, string hash,
        string snapshotJson)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(snapshotJson);
        }
        catch (JsonException exception)
        {
            throw new DomainException($"切块管线模板快照不是合法 JSON：{exception.Message}");
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw new DomainException("切块管线模板快照顶层必须是对象");
            }

            foreach (var property in root.EnumerateObject())
            {
                if (property.Name is not ("version" or "preset" or "target_chars" or "overlap_chars"
                        or "overlap_percent" or "parent_child" or "table_rows_per_chunk"))
                {
                    throw new DomainException($"切块管线模板快照出现未声明的字段：{property.Name}");
                }
            }

            var version = ReadInt(root, "version", true);
            if (version != SupportedSnapshotVersion)
            {
                throw new DomainException($"不支持的切块管线模板快照版本：{version}");
            }

            var preset = root.TryGetProperty("preset", out var presetElement)
                ? presetElement.GetString()
                : null;
            if (!string.IsNullOrWhiteSpace(preset) && !AiKnowledgeChunkingPresets.IsKnown(preset!))
            {
                throw new DomainException($"切块管线模板快照引用了未知预设：{preset}");
            }

            var policy = new ChunkPolicy(
                Preset: string.IsNullOrWhiteSpace(preset) ? null : preset!.Trim().ToLowerInvariant(),
                Sizing: ReadOptionalSizing(root),
                OverlapPercent: ReadOptionalInt(root, "overlap_percent"),
                ParentChild: ReadOptionalBool(root, "parent_child"),
                TableRowsPerChunk: ReadOptionalInt(root, "table_rows_per_chunk"));
            return new AiKnowledgeChunkPipelineExecution(pipelineVersionId,
                AiKnowledgeChunkPipeline.KindTemplate, hash, null, policy);
        }
    }

    /// <summary>从 DSL 构建执行模型（同时完成静态白名单校验）。</summary>
    public static AiKnowledgeChunkPipelineExecution FromDsl(long pipelineVersionId, string hash, string dslJson)
        => new(pipelineVersionId, AiKnowledgeChunkPipeline.KindDsl, hash,
            ChunkPipelineDsl.Parse(dslJson), null);

    /// <summary>
    /// 构建规范化模板快照：只写入显式声明过的字段、键序固定，同一策略在任何输入顺序下产出同串。
    /// 快照是绑定后切块的唯一生效来源，因此必须可复算哈希。
    /// </summary>
    public static string BuildTemplateSnapshot(ChunkPolicy policy)
    {
        var builder = new StringBuilder();
        builder.Append("{\"version\":").Append(SupportedSnapshotVersion);
        if (!string.IsNullOrWhiteSpace(policy.Preset))
        {
            builder.Append(",\"preset\":\"").Append(policy.Preset).Append('"');
        }

        if (policy.Sizing?.TargetChars is { } targetChars)
        {
            builder.Append(",\"target_chars\":").Append(targetChars.ToString(CultureInfo.InvariantCulture));
        }

        if (policy.Sizing?.OverlapChars is { } overlapChars)
        {
            builder.Append(",\"overlap_chars\":").Append(overlapChars.ToString(CultureInfo.InvariantCulture));
        }

        if (policy.OverlapPercent is { } overlapPercent)
        {
            builder.Append(",\"overlap_percent\":").Append(overlapPercent.ToString(CultureInfo.InvariantCulture));
        }

        if (policy.ParentChild is { } parentChild)
        {
            builder.Append(",\"parent_child\":").Append(parentChild ? "true" : "false");
        }

        if (policy.TableRowsPerChunk is { } tableRowsPerChunk)
        {
            builder.Append(",\"table_rows_per_chunk\":")
                .Append(tableRowsPerChunk.ToString(CultureInfo.InvariantCulture));
        }

        builder.Append('}');
        return builder.ToString();
    }

    /// <summary>模板快照哈希：对规范化快照取 SHA-256，与 DSL 哈希同口径（小写十六进制）。</summary>
    public static string ComputeTemplateHash(string snapshotJson)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(snapshotJson))).ToLowerInvariant();

    /// <summary>从持久化实体构建执行模型；未启用/载荷缺失返回 null。</summary>
    public static AiKnowledgeChunkPipelineExecution? FromEntity(AiKnowledgeChunkPipeline? entity)
    {
        if (entity is null || !entity.Enabled)
        {
            return null;
        }

        return entity.Kind == AiKnowledgeChunkPipeline.KindDsl
            ? FromDsl(entity.Id, entity.PipelineHash, entity.DslJson!)
            : FromTemplate(entity.Id, entity.PipelineHash, entity.TemplateSnapshotJson!);
    }

    private static ChunkSizingOverride? ReadOptionalSizing(JsonElement root)
    {
        var hasTarget = root.TryGetProperty("target_chars", out _);
        var hasOverlap = root.TryGetProperty("overlap_chars", out _);
        return hasTarget || hasOverlap
            ? new ChunkSizingOverride(ReadOptionalInt(root, "target_chars"), ReadOptionalInt(root, "overlap_chars"))
            : null;
    }

    private static int? ReadOptionalInt(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var element))
        {
            return null;
        }

        if (element.ValueKind == JsonValueKind.Null)
        {
            throw new DomainException($"切块管线模板快照字段 {name} 不得为 null，省略即未声明");
        }

        return ReadInt(root, name, true);
    }

    private static bool? ReadOptionalBool(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var element))
        {
            return null;
        }

        if (element.ValueKind == JsonValueKind.True)
        {
            return true;
        }

        if (element.ValueKind == JsonValueKind.False)
        {
            return false;
        }

        throw new DomainException($"切块管线模板快照字段 {name} 必须是布尔值");
    }

    private static int ReadInt(JsonElement root, string name, bool required)
    {
        if (!root.TryGetProperty(name, out var element))
        {
            if (required)
            {
                throw new DomainException($"切块管线模板快照缺少必需字段：{name}");
            }

            return 0;
        }

        if (element.ValueKind != JsonValueKind.Number || !element.TryGetInt32(out var value))
        {
            throw new DomainException($"切块管线模板快照字段 {name} 必须是整数");
        }

        return value;
    }
}
