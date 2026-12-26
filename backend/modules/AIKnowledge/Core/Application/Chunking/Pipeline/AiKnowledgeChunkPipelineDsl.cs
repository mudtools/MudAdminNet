using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.AiKnowledge.Application.Chunking.Pipeline;

/// <summary>
/// 切块管线 DSL：闭集白名单算子序列，纯声明式、无任意代码执行。
/// <para>
/// 解析是严格模式：未知字段一律拒绝；源算子（split/qa_parse/title_hierarchy/table_rows_per_chunk/parent_child）
/// 有且仅有一个且必须位于首位；变换算子（filter/merge）在其后按序执行。步数上限内静态校验，
/// 任何结构异常都在入库前抛出可读领域异常，不允许宽松反序列化。
/// </para>
/// </summary>
public abstract record ChunkPipelineOperator(string Op)
{
    public const string Split = "split";
    public const string Merge = "merge";
    public const string Filter = "filter";
    public const string ParentChild = "parent_child";
    public const string QaParse = "qa_parse";
    public const string TitleHierarchy = "title_hierarchy";
    public const string TableRowsPerChunk = "table_rows_per_chunk";

    /// <summary>源算子集合：决定整篇如何首轮成块，互斥且唯一。</summary>
    public static readonly string[] SourceOps = [Split, QaParse, TitleHierarchy, TableRowsPerChunk, ParentChild];

    /// <summary>变换算子集合：在源算子产出之上做后处理。</summary>
    public static readonly string[] TransformOps = [Filter, Merge];
}

/// <summary>切分源算子：sentence（语义）/char（递归字符）/paragraph（段落）/length（定长）。</summary>
public sealed record SplitOperator(string Mode, int? Size) : ChunkPipelineOperator(ChunkPipelineOperator.Split);

/// <summary>合并算子：by_heading（同标题相邻合并）/by_size（按目标字符贪心合并）。</summary>
public sealed record MergeOperator(string Mode, int? TargetChars) : ChunkPipelineOperator(ChunkPipelineOperator.Merge);

/// <summary>过滤算子：min_len/drop_empty/drop_duplicates。</summary>
public sealed record FilterOperator(string Mode, int? MinLen) : ChunkPipelineOperator(ChunkPipelineOperator.Filter);

/// <summary>父子算子：按给定分隔符生成隐藏父行 + 可见子行。</summary>
public sealed record ParentChildOperator(IReadOnlyList<string> Delims) : ChunkPipelineOperator(ChunkPipelineOperator.ParentChild);

/// <summary>问答成块源算子。</summary>
public sealed record QaParseOperator() : ChunkPipelineOperator(ChunkPipelineOperator.QaParse);

/// <summary>标题层级源算子：levels 层级深度、cap 单块上限、root_as_heading 根标题是否成块。</summary>
public sealed record TitleHierarchyOperator(int Levels, int Cap, bool RootAsHeading)
    : ChunkPipelineOperator(ChunkPipelineOperator.TitleHierarchy);

/// <summary>表格行粒度源算子：每 N 个数据行一片。</summary>
public sealed record TableRowsPerChunkOperator(int Rows)
    : ChunkPipelineOperator(ChunkPipelineOperator.TableRowsPerChunk);

/// <summary>校验通过的 DSL 模型与稳定哈希（用于 digest 与「生效来源」展示）。</summary>
public sealed record ChunkPipelineDsl(int Version, IReadOnlyList<ChunkPipelineOperator> Operators, string Hash)
{
    public const int SupportedVersion = 1;

    /// <summary>算子步数上限：静态拒绝超长序列，避免解释期无界展开。</summary>
    public const int MaxOperators = 24;

    /// <summary>解析并静态校验 DSL JSON；任何非法结构抛出 <see cref="DomainException"/>。</summary>
    public static ChunkPipelineDsl Parse(string dslJson)
    {
        if (string.IsNullOrWhiteSpace(dslJson))
        {
            throw new DomainException("切块管线 DSL 不能为空");
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(dslJson);
        }
        catch (JsonException exception)
        {
            throw new DomainException($"切块管线 DSL 不是合法 JSON：{exception.Message}");
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw new DomainException("切块管线 DSL 顶层必须是对象");
            }

            var version = ReadInt(root, "version", required: true);
            if (version != SupportedVersion)
            {
                throw new DomainException($"不支持的切块管线 DSL 版本：{version}（仅支持 v{SupportedVersion}）");
            }

            RejectUnknown(root, "version", "operators");
            if (!root.TryGetProperty("operators", out var operatorsElement)
                || operatorsElement.ValueKind != JsonValueKind.Array)
            {
                throw new DomainException("切块管线 DSL 必须包含 operators 数组");
            }

            var operators = new List<ChunkPipelineOperator>();
            foreach (var element in operatorsElement.EnumerateArray())
            {
                operators.Add(ParseOperator(element));
            }

            if (operators.Count == 0)
            {
                throw new DomainException("切块管线 DSL 至少要有一个算子");
            }
            if (operators.Count > MaxOperators)
            {
                throw new DomainException($"切块管线 DSL 算子数超过上限 {MaxOperators}");
            }

            ValidateShape(operators);
            return new ChunkPipelineDsl(version, operators, ComputeHash(operators));
        }
    }

    /// <summary>计算规范化哈希：算子顺序敏感、键序稳定，同一语义 DSL 在任何空白/键序下产出同值。</summary>
    public static string ComputeHash(IReadOnlyList<ChunkPipelineOperator> operators)
    {
        var builder = new StringBuilder();
        builder.Append("{\"version\":").Append(SupportedVersion).Append(',');
        builder.Append("\"operators\":[");
        for (var index = 0; index < operators.Count; index++)
        {
            if (index > 0)
            {
                builder.Append(',');
            }
            AppendOperator(builder, operators[index]);
        }

        builder.Append("]}");
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString()))).ToLowerInvariant();
    }

    private static void AppendOperator(StringBuilder builder, ChunkPipelineOperator op)
    {
        builder.Append("{\"op\":\"").Append(op.Op).Append('"');
        switch (op)
        {
            case SplitOperator split:
                builder.Append(",\"mode\":\"").Append(split.Mode).Append('"');
                if (split.Size is { } size)
                {
                    builder.Append(",\"size\":").Append(size);
                }

                break;
            case MergeOperator merge:
                builder.Append(",\"mode\":\"").Append(merge.Mode).Append('"');
                if (merge.TargetChars is { } target)
                {
                    builder.Append(",\"target_chars\":").Append(target);
                }

                break;
            case FilterOperator filter:
                builder.Append(",\"mode\":\"").Append(filter.Mode).Append('"');
                if (filter.MinLen is { } minLen)
                {
                    builder.Append(",\"min_len\":").Append(minLen);
                }

                break;
            case ParentChildOperator parentChild:
                builder.Append(",\"delims\":[");
                for (var i = 0; i < parentChild.Delims.Count; i++)
                {
                    if (i > 0)
                    {
                        builder.Append(',');
                    }

                    builder.Append('"').Append(Escape(parentChild.Delims[i])).Append('"');
                }

                builder.Append(']');
                break;
            case TitleHierarchyOperator hierarchy:
                builder.Append(",\"cap\":").Append(hierarchy.Cap);
                builder.Append(",\"levels\":").Append(hierarchy.Levels);
                builder.Append(",\"root_as_heading\":").Append(hierarchy.RootAsHeading ? "true" : "false");
                break;
            case TableRowsPerChunkOperator table:
                builder.Append(",\"rows\":").Append(table.Rows);
                break;
        }

        builder.Append('}');
    }

    private static string Escape(string value) => value.Replace("\\", "\\\\").Replace("\"", "\\\"");

    private static ChunkPipelineOperator ParseOperator(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            throw new DomainException("切块管线算子必须是对象");
        }

        var op = ReadString(element, "op", required: true);
        if (!IsKnownOperator(op))
        {
            throw new DomainException($"未知的切块管线算子：{op}");
        }

        RejectUnknown(element, op switch
        {
            ChunkPipelineOperator.Split => ["op", "mode", "size"],
            ChunkPipelineOperator.Merge => ["op", "mode", "target_chars"],
            ChunkPipelineOperator.Filter => ["op", "mode", "min_len"],
            ChunkPipelineOperator.ParentChild => ["op", "delims"],
            ChunkPipelineOperator.TitleHierarchy => ["op", "levels", "cap", "root_as_heading"],
            ChunkPipelineOperator.TableRowsPerChunk => ["op", "rows"],
            _ => ["op"]
        });

        return op switch
        {
            ChunkPipelineOperator.Split => ParseSplit(element),
            ChunkPipelineOperator.Merge => ParseMerge(element),
            ChunkPipelineOperator.Filter => ParseFilter(element),
            ChunkPipelineOperator.ParentChild => ParseParentChild(element),
            ChunkPipelineOperator.QaParse => new QaParseOperator(),
            ChunkPipelineOperator.TitleHierarchy => ParseTitleHierarchy(element),
            ChunkPipelineOperator.TableRowsPerChunk => ParseTableRows(element),
            _ => throw new DomainException($"未知的切块管线算子：{op}")
        };
    }

    private static bool IsKnownOperator(string op)
        => ChunkPipelineOperator.SourceOps.Contains(op)
           || ChunkPipelineOperator.TransformOps.Contains(op)
           || op is ChunkPipelineOperator.QaParse;

    private static SplitOperator ParseSplit(JsonElement element)
    {
        var mode = ReadString(element, "mode", required: true);
        int? size = null;
        if (element.TryGetProperty("size", out _))
        {
            size = ReadInt(element, "size", required: true);
        }

        switch (mode)
        {
            case "sentence" or "char" or "paragraph":
                if (size is not null)
                {
                    throw new DomainException($"split({mode}) 不接受 size 参数");
                }

                return new SplitOperator(mode, null);
            case "length":
                if (size is not > 0)
                {
                    throw new DomainException("split(length) 必须提供正数 size");
                }

                return new SplitOperator(mode, size);
            default:
                throw new DomainException($"未知的 split 模式：{mode}");
        }
    }

    private static MergeOperator ParseMerge(JsonElement element)
    {
        var mode = ReadString(element, "mode", required: true);
        int? target = element.TryGetProperty("target_chars", out _) ? ReadInt(element, "target_chars", true) : null;
        switch (mode)
        {
            case "by_heading":
                if (target is not null)
                {
                    throw new DomainException("merge(by_heading) 不接受 target_chars 参数");
                }

                return new MergeOperator(mode, null);
            case "by_size":
                if (target is not > 0)
                {
                    throw new DomainException("merge(by_size) 必须提供正数 target_chars");
                }

                return new MergeOperator(mode, target);
            default:
                throw new DomainException($"未知的 merge 模式：{mode}");
        }
    }

    private static FilterOperator ParseFilter(JsonElement element)
    {
        var mode = ReadString(element, "mode", required: true);
        int? minLen = element.TryGetProperty("min_len", out _) ? ReadInt(element, "min_len", true) : null;
        switch (mode)
        {
            case "drop_empty" or "drop_duplicates":
                if (minLen is not null)
                {
                    throw new DomainException($"filter({mode}) 不接受 min_len 参数");
                }

                return new FilterOperator(mode, null);
            case "min_len":
                if (minLen is not >= 0)
                {
                    throw new DomainException("filter(min_len) 必须提供非负 min_len");
                }

                return new FilterOperator(mode, minLen);
            default:
                throw new DomainException($"未知的 filter 模式：{mode}");
        }
    }

    private static ParentChildOperator ParseParentChild(JsonElement element)
    {
        if (!element.TryGetProperty("delims", out var delims) || delims.ValueKind != JsonValueKind.Array)
        {
            throw new DomainException("parent_child 必须提供 delims 数组");
        }

        var values = new List<string>();
        foreach (var item in delims.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String || string.IsNullOrEmpty(item.GetString()))
            {
                throw new DomainException("parent_child 的 delims 必须是非空字符串");
            }

            values.Add(item.GetString()!);
        }

        if (values.Count == 0)
        {
            throw new DomainException("parent_child 的 delims 不能为空");
        }

        return new ParentChildOperator(values);
    }

    private static TitleHierarchyOperator ParseTitleHierarchy(JsonElement element)
    {
        var levels = element.TryGetProperty("levels", out _) ? ReadInt(element, "levels", true) : 3;
        var cap = element.TryGetProperty("cap", out _) ? ReadInt(element, "cap", true) : 0;
        var rootAsHeading = false;
        if (element.TryGetProperty("root_as_heading", out var root))
        {
            if (root.ValueKind == JsonValueKind.True)
            {
                rootAsHeading = true;
            }
            else if (root.ValueKind != JsonValueKind.False)
            {
                throw new DomainException("切块管线 DSL 字段 root_as_heading 必须是布尔值");
            }
        }
        if (levels is < 1 or > 6)
        {
            throw new DomainException("title_hierarchy 的 levels 必须在 1~6 之间");
        }
        if (cap is < 0)
        {
            throw new DomainException("title_hierarchy 的 cap 不能为负");
        }

        return new TitleHierarchyOperator(levels, cap, rootAsHeading);
    }

    private static TableRowsPerChunkOperator ParseTableRows(JsonElement element)
    {
        var rows = ReadInt(element, "rows", required: true);
        if (rows is < 1 or > 1000)
        {
            throw new DomainException("table_rows_per_chunk 的 rows 必须在 1~1000 之间");
        }

        return new TableRowsPerChunkOperator(rows);
    }

    /// <summary>结构约束：源算子唯一且在首位，其余必须是变换算子。</summary>
    private static void ValidateShape(List<ChunkPipelineOperator> operators)
    {
        var sourceCount = 0;
        for (var index = 0; index < operators.Count; index++)
        {
            var op = operators[index].Op;
            var isSource = ChunkPipelineOperator.SourceOps.Contains(op);
            if (isSource)
            {
                sourceCount++;
                if (index != 0)
                {
                    throw new DomainException($"源算子 {op} 必须位于 DSL 首位");
                }
            }
            else if (!ChunkPipelineOperator.TransformOps.Contains(op))
            {
                throw new DomainException($"未知的切块管线算子：{op}");
            }
        }

        if (sourceCount != 1)
        {
            throw new DomainException("切块管线 DSL 必须有且仅有一个源算子（split/qa_parse/title_hierarchy/table_rows_per_chunk/parent_child）");
        }
    }

    private static void RejectUnknown(JsonElement element, params string[] allowed)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (allowed.Contains(property.Name, StringComparer.Ordinal))
            {
                continue;
            }
            throw new DomainException($"切块管线 DSL 出现未声明的字段：{property.Name}");
        }
    }

    private static string ReadString(JsonElement element, string name, bool required)
    {
        if (!element.TryGetProperty(name, out var value))
        {
            if (required)
            {
                throw new DomainException($"切块管线 DSL 缺少必需字段：{name}");
            }

            return string.Empty;
        }

        if (value.ValueKind != JsonValueKind.String)
        {
            throw new DomainException($"切块管线 DSL 字段 {name} 必须是字符串");
        }

        return value.GetString()!;
    }

    private static int ReadInt(JsonElement element, string name, bool required)
    {
        if (!element.TryGetProperty(name, out var value))
        {
            if (required)
            {
                throw new DomainException($"切块管线 DSL 缺少必需字段：{name}");
            }

            return 0;
        }

        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var parsed))
        {
            throw new DomainException($"切块管线 DSL 字段 {name} 必须是整数");
        }

        return parsed;
    }
}
