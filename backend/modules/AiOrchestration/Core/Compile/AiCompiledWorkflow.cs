using System.Text.Json;

using MudAdmin.Api.Contracts.Ai;

namespace MudAdmin.Modules.AiOrchestration.Compile;

/// <summary>编译后节点：类型与参数均已通过组件描述符校验，可直接被调度器消费。</summary>
public sealed record AiCompiledNode(
    string NodeId,
    string Type,
    string Name,
    JsonElement? Params,
    AiNodeComponentDescriptor Descriptor,
    string? ParentId = null)
{
    /// <summary>读取字符串参数；缺失返回 null。</summary>
    public string? StringParam(string name)
        => Params is { ValueKind: JsonValueKind.Object } value && value.TryGetProperty(name, out var property)
            && property.ValueKind == JsonValueKind.String
                ? property.GetString()
                : null;

    /// <summary>读取整型参数；缺失或非法返回 null。</summary>
    public int? IntParam(string name)
        => Params is { ValueKind: JsonValueKind.Object } value && value.TryGetProperty(name, out var property)
            && property.ValueKind is JsonValueKind.Number && property.TryGetInt32(out var parsed)
                ? parsed
                : null;
}

/// <summary>编译后边：语义已归一化（kind 小写、端点存在）。</summary>
public sealed record AiCompiledEdge(string From, string To, string Kind, string? Condition, string? DataFrom);

/// <summary>
/// 编译产物：拓扑 + 唯一 Begin + 终态集合 + 语义哈希。执行器只依赖本对象，不重新解析 DSL。
/// </summary>
public sealed record AiCompiledWorkflow(
    AiWorkflowDsl Dsl,
    IReadOnlyList<AiCompiledNode> Nodes,
    IReadOnlyList<AiCompiledEdge> Edges,
    AiCompiledNode Begin,
    IReadOnlyList<AiCompiledNode> Terminals,
    string SemanticHash)
{
    private readonly Lazy<IReadOnlyDictionary<string, AiCompiledNode>> _nodesById =
        new(Nodes.ToDictionary(static node => node.NodeId, StringComparer.Ordinal));

    /// <summary>按 nodeId 索引（同一图内 nodeId 唯一，编译器已保证）。</summary>
    public IReadOnlyDictionary<string, AiCompiledNode> NodesById => _nodesById.Value;

    /// <summary>出边索引。</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<AiCompiledEdge>> Outgoing { get; init; }
        = Edges.GroupBy(static edge => edge.From, StringComparer.Ordinal)
            .ToDictionary(static group => group.Key, static group => (IReadOnlyList<AiCompiledEdge>)group.ToList(),
                StringComparer.Ordinal);

    /// <summary>入边索引。</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<AiCompiledEdge>> Incoming { get; init; }
        = Edges.GroupBy(static edge => edge.To, StringComparer.Ordinal)
            .ToDictionary(static group => group.Key, static group => (IReadOnlyList<AiCompiledEdge>)group.ToList(),
                StringComparer.Ordinal);
}
