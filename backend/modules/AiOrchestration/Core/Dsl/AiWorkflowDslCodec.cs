using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Modules.AiOrchestration.Dsl;

/// <summary>
/// 编排 DSL 的归一化与语义哈希口径（FR-A.2）：
/// <list type="bullet">
/// <item>语义哈希只覆盖 schemaVersion / nodes(nodeId,type,name,params,displayName,parentId) /
/// edges(from,to,kind,condition,dataFrom) / variables；</item>
/// <item><c>layout</c> 是纯展示元数据，随草稿保存但<strong>不参与</strong>哈希、编译缓存键与运行态；</item>
/// <item>节点/边/变量按稳定序输出后再哈希，消除 JSON 书写顺序差异。</item>
/// </list>
/// </summary>
public static class AiWorkflowDslCodec
{
    /// <summary>编译器版本：参与发布快照固化与恢复校验；编译规则变化必须递增。</summary>
    public const string CompilerVersion = "1.1.0";

    /// <summary>计算语义哈希（小写十六进制 SHA-256）。</summary>
    public static string SemanticHash(AiWorkflowDsl dsl)
    {
        ArgumentNullException.ThrowIfNull(dsl);
        var json = SerializeSemantic(dsl);
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(json));
        return Convert.ToHexStringLower(bytes);
    }

    /// <summary>序列化语义子集（确定性序）；仅供哈希与编译缓存键使用。</summary>
    public static string SerializeSemantic(AiWorkflowDsl dsl)
    {
        var semantic = new SortedSemanticDocument
        {
            SchemaVersion = dsl.SchemaVersion,
            Nodes = dsl.Nodes
                .OrderBy(static node => node.NodeId, StringComparer.Ordinal)
                .Select(node => new SortedSemanticNode
                {
                    NodeId = node.NodeId,
                    Type = node.Type,
                    Name = node.Name,
                    DisplayName = node.DisplayName,
                    ParentId = node.ParentId,
                    Params = node.Params is null ? null : JsonSerializer.Serialize(node.Params.Value, JsonDefaults.Web),
                })
                .ToList(),
            Edges = dsl.Edges
                .OrderBy(static edge => edge.From, StringComparer.Ordinal)
                .ThenBy(static edge => edge.To, StringComparer.Ordinal)
                .ThenBy(static edge => edge.Kind, StringComparer.Ordinal)
                .Select(edge => new SortedSemanticEdge
                {
                    From = edge.From,
                    To = edge.To,
                    Kind = edge.Kind,
                    Condition = edge.Condition,
                    DataFrom = edge.DataFrom,
                })
                .ToList(),
            Variables = dsl.Variables is null
                ? []
                : dsl.Variables
                    .OrderBy(static pair => pair.Key, StringComparer.Ordinal)
                    .Select(pair => new SortedSemanticVariable
                    {
                        Name = pair.Key,
                        Type = pair.Value.Type,
                        Value = pair.Value.Value is null ? null : JsonSerializer.Serialize(pair.Value.Value, JsonDefaults.Web),
                    })
                    .ToList(),
        };

        return JsonSerializer.Serialize(semantic, JsonDefaults.Web);
    }

    /// <summary>
    /// 归一化副本：去除首尾空白、类型与边语义大小写归一到常量口径；不修改入参。
    /// </summary>
    public static AiWorkflowDsl Normalize(AiWorkflowDsl dsl)
    {
        ArgumentNullException.ThrowIfNull(dsl);

        var nodes = dsl.Nodes
            .Select(node => node with
            {
                NodeId = node.NodeId.Trim(),
                Type = NormalizeNodeType(node.Type),
                Name = node.Name?.Trim() ?? string.Empty,
                DisplayName = node.DisplayName?.Trim(),
                ParentId = string.IsNullOrWhiteSpace(node.ParentId) ? null : node.ParentId.Trim(),
            })
            .ToList();

        var edges = dsl.Edges
            .Select(edge => edge with
            {
                From = edge.From.Trim(),
                To = edge.To.Trim(),
                Kind = NormalizeEdgeKind(edge.Kind),
                Condition = string.IsNullOrWhiteSpace(edge.Condition) ? null : edge.Condition.Trim(),
                DataFrom = string.IsNullOrWhiteSpace(edge.DataFrom) ? null : edge.DataFrom.Trim(),
            })
            .ToList();

        var variables = dsl.Variables is null
            ? null
            : dsl.Variables.ToDictionary(
                pair => pair.Key.Trim(),
                pair => pair.Value with
                {
                    Type = string.IsNullOrWhiteSpace(pair.Value.Type) ? "string" : pair.Value.Type.Trim().ToLowerInvariant(),
                },
                StringComparer.Ordinal);

        var layout = dsl.Layout is null
            ? null
            : dsl.Layout.ToDictionary(
                pair => pair.Key.Trim(),
                pair => pair.Value,
                StringComparer.Ordinal);

        return dsl with { Nodes = nodes, Edges = edges, Variables = variables, Layout = layout };
    }

    /// <summary>类型归一：缺失/未知原样返回（由编译器拒绝，避免把错误值静默改写成另一个合法值）。</summary>
    public static string NormalizeNodeType(string? type)
        => string.IsNullOrWhiteSpace(type) ? string.Empty : type.Trim();

    /// <summary>边语义归一；未知值原样返回，交由编译器拒绝。</summary>
    public static string NormalizeEdgeKind(string? kind)
        => string.IsNullOrWhiteSpace(kind) ? string.Empty : kind.Trim().ToLowerInvariant();

    private sealed class SortedSemanticDocument
    {
        public int SchemaVersion { get; set; }
        public List<SortedSemanticNode> Nodes { get; set; } = [];
        public List<SortedSemanticEdge> Edges { get; set; } = [];
        public List<SortedSemanticVariable> Variables { get; set; } = [];
    }

    private sealed class SortedSemanticNode
    {
        public string NodeId { get; set; } = string.Empty;
        public string Type { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string? DisplayName { get; set; }
        public string? ParentId { get; set; }
        public string? Params { get; set; }
    }

    private sealed class SortedSemanticEdge
    {
        public string From { get; set; } = string.Empty;
        public string To { get; set; } = string.Empty;
        public string Kind { get; set; } = string.Empty;
        public string? Condition { get; set; }
        public string? DataFrom { get; set; }
    }

    private sealed class SortedSemanticVariable
    {
        public string Name { get; set; } = string.Empty;
        public string Type { get; set; } = "string";
        public string? Value { get; set; }
    }
}
