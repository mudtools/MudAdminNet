using System.Text.Json;
using System.Text.RegularExpressions;

using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiOrchestration.Components;
using MudAdmin.Modules.AiOrchestration.Components.Nodes.Gates;
using MudAdmin.Modules.AiOrchestration.Dsl;
using MudAdmin.Modules.AiOrchestration.Expressions;
using MudAdmin.Modules.AiOrchestration.Runtime;
using MudAdmin.SharedKernel.Options;
using MudAdmin.SharedKernel.Utils;

namespace MudAdmin.Modules.AiOrchestration.Compile;

/// <summary>
/// 编排编译器：保存/发布的唯一权威校验。
/// 覆盖拒绝矩阵：DSL/版本、节点身份与类型、paramSchema、边语义与端点、作用域（parentId）与宏结构、
/// Begin 与终态可达、分层环、fan_out/fan_in 配对、输入规则（dataFrom/inputMap）、分支门条件、
/// 变量声明与引用、模板占位引用。
/// 本编译器只做静态校验，不执行任何节点副作用；失败一律拒绝保存/发布，不做降级放行。
/// </summary>
public sealed partial class AiWorkflowCompiler(
    IAiNodeComponentRegistry components,
    IOptionsMonitor<AiSandboxOptions> sandboxOptions,
    IOptionsMonitor<AiOrchestrationOptions> orchestrationOptions) : IAiWorkflowCompilePort
{
    /// <summary>节点重试策略不允许声明时的编译 issue code。</summary>
    private const string NodeRetryNotAllowed = "NODE_RETRY_NOT_ALLOWED";

    /// <summary>变量声明合法类型。</summary>
    private static readonly HashSet<string> VariableTypes =
        new(StringComparer.Ordinal) { "string", "number", "boolean", "json" };

    /// <summary>表达式/模板保留根（系统内置上下文，无需声明）。</summary>
    private static readonly HashSet<string> ReservedRoots =
        new(StringComparer.Ordinal) { "sys", "item", "index", "now" };

    /// <summary>子图宏类型：自身是普通拓扑节点，子节点经 parentId 折叠到宏作用域。</summary>
    private static readonly HashSet<string> MacroTypes =
        new(StringComparer.Ordinal) { AiNodeTypes.Loop, AiNodeTypes.Parallel };

    /// <summary>需要显式声明数据来源的节点类型（多上游且无 dataFrom/inputMap 时拒绝）。</summary>
    private static readonly HashSet<string> DataConsumingTypes =
        new(StringComparer.Ordinal)
        {
            AiNodeTypes.Llm, AiNodeTypes.Agent, AiNodeTypes.Retrieval, AiNodeTypes.Tool,
            AiNodeTypes.Message, AiNodeTypes.Approval, AiNodeTypes.UserFillUp
        };

    private static readonly Regex NodeIdPattern = ValidationPatterns.Identifier64();

    private readonly IAiNodeComponentRegistry _components = components ?? throw new ArgumentNullException(nameof(components));

    /// <summary>编译 DSL；<paramref name="request"/> 非空时等价于 <c>Compile(request.Dsl)</c>。</summary>
    public AiOrchestrationCompileResult Compile(AiOrchestrationCompileRequest request)
        => Compile(request?.Dsl);

    /// <summary>编译 DSL，返回问题与语义哈希（成功时非空）。</summary>
    public AiOrchestrationCompileResult Compile(AiWorkflowDsl? dsl)
    {
        if (dsl is null)
        {
            return Failure([Issue(string.Empty, "dsl", AiWorkflowCompileCodes.DslInvalid, "编排 DSL 为空")], 0);
        }

        var normalized = AiWorkflowDslCodec.Normalize(dsl);
        var issues = new List<AiOrchestrationCompileIssue>();

        if (normalized.SchemaVersion != AiWorkflowDsl.SupportedSchemaVersion)
        {
            issues.Add(Issue(string.Empty, "schemaVersion", AiWorkflowCompileCodes.SchemaVersionUnsupported,
                $"不支持的 schemaVersion：{normalized.SchemaVersion}（当前支持 {AiWorkflowDsl.SupportedSchemaVersion}）"));
        }

        if (normalized.Nodes.Count == 0)
        {
            issues.Add(Issue(string.Empty, "nodes", AiWorkflowCompileCodes.DslInvalid, "编排图必须至少包含一个节点"));
            return Failure(issues, normalized.SchemaVersion);
        }

        // 总闸关闭时运行期必然拒绝，发布前即给出可见问题，避免管理端误以为已可运行
        if (!orchestrationOptions.CurrentValue.Enabled)
        {
            issues.Add(Issue(string.Empty, "orchestration", AiWorkflowCompileCodes.OrchestrationDisabled,
                "编排引擎总闸已关闭（Ai:Orchestration:Enabled=false），无法发布编排图，请联系管理员开启"));
        }

        var nodes = ValidateNodes(normalized, issues);
        var edges = ValidateEdges(normalized, nodes, issues);
        var variables = ValidateVariables(normalized, issues);
        var allowedRoots = BuildAllowedRoots(nodes.Keys, variables.Keys);

        ValidateScopes(nodes, edges, issues);
        ValidateBegin(nodes, edges, issues);
        ValidateBranches(nodes, edges, allowedRoots, issues);
        ValidateReachabilityAndCycles(nodes, edges, issues);
        ValidateTerminals(nodes, edges, issues);
        ValidateFanPairing(edges, issues);
        ValidateInputMaps(nodes, edges, issues);
        ValidateInputRules(nodes, edges, issues);
        ValidateParamTemplates(nodes, allowedRoots, issues);
        ValidateRetryPolicies(nodes.Values, issues);

        if (issues.Count > 0)
        {
            return Failure(issues, normalized.SchemaVersion);
        }

        var begin = nodes.Values.First(static node => node.Type == AiNodeTypes.Begin
                                                    && node.ParentId is null);
        var terminals = nodes.Values
            .Where(node => node.ParentId is null && !edges.Any(edge => edge.From == node.NodeId))
            .OrderBy(static node => node.NodeId, StringComparer.Ordinal)
            .ToList();
        var semanticHash = AiWorkflowDslCodec.SemanticHash(normalized);

        return new AiOrchestrationCompileResult(
            true,
            [],
            semanticHash,
            normalized.SchemaVersion,
            AiWorkflowDslCodec.CompilerVersion);
    }

    /// <summary>仅做轻量结构校验并返回语义哈希，供草稿即时回显（失败返回 null）。</summary>
    public string? TryNormalizeHash(AiWorkflowDsl dsl)
    {
        var result = Compile(dsl);
        return result.Success ? result.SemanticHash : null;
    }

    private Dictionary<string, AiCompiledNode> ValidateNodes(AiWorkflowDsl dsl,
        List<AiOrchestrationCompileIssue> issues)
    {
        var nodes = new Dictionary<string, AiCompiledNode>(StringComparer.Ordinal);
        foreach (var node in dsl.Nodes)
        {
            if (string.IsNullOrWhiteSpace(node.NodeId))
            {
                issues.Add(Issue(node.NodeId, "nodeId", AiWorkflowCompileCodes.NodeIdMissing, "节点缺少 nodeId"));
                continue;
            }

            if (!NodeIdPattern.IsMatch(node.NodeId))
            {
                issues.Add(Issue(node.NodeId, "nodeId", AiWorkflowCompileCodes.NodeIdMalformed,
                    $"nodeId 非法：{node.NodeId}（须为字母/下划线开头的 1~64 位标识）"));
                continue;
            }

            if (nodes.ContainsKey(node.NodeId))
            {
                issues.Add(Issue(node.NodeId, "nodeId", AiWorkflowCompileCodes.NodeIdDuplicate,
                    $"nodeId 重复：{node.NodeId}"));
                continue;
            }

            if (string.IsNullOrWhiteSpace(node.Name))
            {
                issues.Add(Issue(node.NodeId, "name", AiWorkflowCompileCodes.NodeNameMissing, "节点名称为空"));
            }

            var descriptor = _components.Find(node.Type);
            if (descriptor is null)
            {
                issues.Add(Issue(node.NodeId, "type", AiWorkflowCompileCodes.NodeTypeUnknown,
                    $"未知节点类型：{node.Type}"));
                continue;
            }

            // Code 节点运行期依赖沙箱端口：总闸关闭时编译拒绝，避免发布后每个运行都失败
            if (node.Type == AiNodeTypes.Code && !sandboxOptions.CurrentValue.Enabled)
            {
                issues.Add(Issue(node.NodeId, "type", AiWorkflowCompileCodes.SandboxDisabled,
                    "代码沙箱未启用（Ai:Sandbox:Enabled=false），无法发布含代码节点的编排图"));
            }

            if (node.Params is { ValueKind: not (JsonValueKind.Object or JsonValueKind.Null or JsonValueKind.Undefined) })
            {
                issues.Add(Issue(node.NodeId, "params", AiWorkflowCompileCodes.NodeParamsNotObject,
                    $"节点参数必须是 JSON 对象（当前 {node.Params.Value.ValueKind}）"));
            }
            else
            {
                foreach (var problem in AiNodeParamSchema.Validate(descriptor.ParamSchema, node.Params))
                {
                    issues.Add(Issue(node.NodeId, ToParamField(problem.Path), MapParamCode(problem.Code), problem.Message));
                }
            }

            nodes[node.NodeId] = new AiCompiledNode(node.NodeId, node.Type, node.Name, node.Params,
                descriptor, node.ParentId);
        }

        return nodes;
    }

    private static List<AiCompiledEdge> ValidateEdges(AiWorkflowDsl dsl,
        Dictionary<string, AiCompiledNode> nodes, List<AiOrchestrationCompileIssue> issues)
    {
        var edges = new List<AiCompiledEdge>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var edge in dsl.Edges)
        {
            if (string.IsNullOrWhiteSpace(edge.Kind) || !AiEdgeKinds.All.Contains(edge.Kind))
            {
                issues.Add(Issue(edge.From, "edges.kind", AiWorkflowCompileCodes.EdgeKindUnknown,
                    $"未知边语义：{edge.Kind}"));
                continue;
            }

            if (string.IsNullOrWhiteSpace(edge.From) || string.IsNullOrWhiteSpace(edge.To)
                || !nodes.ContainsKey(edge.From) || !nodes.ContainsKey(edge.To))
            {
                issues.Add(Issue(edge.From, "edges", AiWorkflowCompileCodes.EdgeNodeMissing,
                    $"边引用了不存在的节点：{edge.From} → {edge.To}"));
                continue;
            }

            if (string.Equals(edge.From, edge.To, StringComparison.Ordinal))
            {
                issues.Add(Issue(edge.From, "edges", AiWorkflowCompileCodes.EdgeSelfLoop,
                    $"存在自环边：{edge.From}"));
                continue;
            }

            var key = $"{edge.From}|{edge.To}|{edge.Kind}";
            if (!seen.Add(key))
            {
                issues.Add(Issue(edge.From, "edges", AiWorkflowCompileCodes.EdgeDuplicate,
                    $"存在重复边：{edge.From} → {edge.To}（{edge.Kind}）"));
                continue;
            }

            edges.Add(new AiCompiledEdge(edge.From, edge.To, edge.Kind, edge.Condition, edge.DataFrom));
        }

        return edges;
    }

    private static Dictionary<string, AiWorkflowVariable> ValidateVariables(AiWorkflowDsl dsl,
        List<AiOrchestrationCompileIssue> issues)
    {
        var variables = new Dictionary<string, AiWorkflowVariable>(StringComparer.Ordinal);
        foreach (var pair in dsl.Variables ?? new Dictionary<string, AiWorkflowVariable>())
        {
            var name = pair.Key;
            if (string.IsNullOrWhiteSpace(name))
            {
                issues.Add(Issue(string.Empty, "variables", AiWorkflowCompileCodes.VariableTypeUnknown, "变量名不能为空"));
                continue;
            }

            if (!VariableTypes.Contains(pair.Value.Type))
            {
                issues.Add(Issue(string.Empty, $"variables.{name}", AiWorkflowCompileCodes.VariableTypeUnknown,
                    $"变量 {name} 声明类型未知：{pair.Value.Type}（合法：{string.Join('/', VariableTypes)}）"));
                continue;
            }

            if (pair.Value.Value is { } value && !VariableValueTypeMatches(pair.Value.Type, value))
            {
                issues.Add(Issue(string.Empty, $"variables.{name}.value", AiWorkflowCompileCodes.VariableTypeUnknown,
                    $"变量 {name} 的初始值类型 {value.ValueKind} 与声明类型 {pair.Value.Type} 不一致"));
            }

            variables[name] = pair.Value;
        }

        return variables;
    }

    private static bool VariableValueTypeMatches(string type, JsonElement value) => type switch
    {
        "string" => value.ValueKind == JsonValueKind.String,
        "number" => value.ValueKind == JsonValueKind.Number,
        "boolean" => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
        _ => true
    };

    private static HashSet<string> BuildAllowedRoots(IEnumerable<string> nodeIds, IEnumerable<string> variableNames)
    {
        var roots = new HashSet<string>(nodeIds, StringComparer.Ordinal);
        foreach (var name in variableNames)
        {
            roots.Add(name);
        }

        foreach (var reserved in ReservedRoots)
        {
            roots.Add(reserved);
        }

        return roots;
    }

    private void ValidateScopes(Dictionary<string, AiCompiledNode> nodes,
        IReadOnlyList<AiCompiledEdge> edges, List<AiOrchestrationCompileIssue> issues)
    {
        foreach (var node in nodes.Values)
        {
            if (node.ParentId is null)
            {
                continue;
            }

            if (!nodes.TryGetValue(node.ParentId, out var parent) || !MacroTypes.Contains(parent.Type))
            {
                issues.Add(Issue(node.NodeId, "parentId", AiWorkflowCompileCodes.MacroParentUnknown,
                    $"parentId 指向的节点不存在或不是子图宏：{node.ParentId}"));
                continue;
            }

            if (MacroTypes.Contains(node.Type))
            {
                issues.Add(Issue(node.NodeId, "parentId", AiWorkflowCompileCodes.MacroScopeInvalid,
                    "子图宏不得嵌套：宏节点的 parentId 必须为空"));
            }

            if (node.Type == AiNodeTypes.Begin)
            {
                issues.Add(Issue(node.NodeId, "type", AiWorkflowCompileCodes.MacroScopeInvalid,
                    "Begin 是顶层入口，不得作为子图成员"));
            }
        }

        foreach (var edge in edges)
        {
            var fromScope = nodes[edge.From].ParentId;
            var toScope = nodes[edge.To].ParentId;
            if (!string.Equals(fromScope, toScope, StringComparison.Ordinal))
            {
                issues.Add(Issue(edge.From, "edges", AiWorkflowCompileCodes.MacroScopeInvalid,
                    $"边跨越作用域（{fromScope ?? "root"} → {toScope ?? "root"}）：{edge.From} → {edge.To}"));
            }
        }

        foreach (var macro in nodes.Values.Where(static node => MacroTypes.Contains(node.Type)))
        {
            ValidateMacroStructure(macro, nodes, edges, issues);
        }
    }

    private void ValidateMacroStructure(AiCompiledNode macro, Dictionary<string, AiCompiledNode> nodes,
        IReadOnlyList<AiCompiledEdge> edges, List<AiOrchestrationCompileIssue> issues)
    {
        var children = nodes.Values.Where(node => string.Equals(node.ParentId, macro.NodeId, StringComparison.Ordinal))
            .ToList();
        if (children.Count == 0)
        {
            issues.Add(Issue(macro.NodeId, "nodes", AiWorkflowCompileCodes.MacroScopeInvalid,
                "子图宏至少需要一个子节点（经 parentId 归属）"));
            return;
        }

        var childIds = children.Select(static node => node.NodeId).ToHashSet(StringComparer.Ordinal);
        var innerEdges = edges.Where(edge => childIds.Contains(edge.From) && childIds.Contains(edge.To)).ToList();

        if (innerEdges.Any(static edge => edge.Kind is AiEdgeKinds.FanOut or AiEdgeKinds.FanIn))
        {
            issues.Add(Issue(macro.NodeId, "edges", AiWorkflowCompileCodes.MacroScopeInvalid,
                "子图内部不支持 fan_out/fan_in：宏本身已提供并发与迭代语义"));
        }

        foreach (var child in children)
        {
            if (child.Params is { ValueKind: JsonValueKind.Object } parameters
                && parameters.TryGetProperty("terminal", out var flag)
                && flag.ValueKind == JsonValueKind.True)
            {
                issues.Add(Issue(child.NodeId, "params.terminal", AiWorkflowCompileCodes.MacroScopeInvalid,
                    "子图内节点不得声明 terminal=true（终态语义只属于顶层图）"));
            }
        }

        var entries = children.Where(child => !innerEdges.Any(edge => edge.To == child.NodeId)).ToList();
        if (entries.Count != 1)
        {
            issues.Add(Issue(macro.NodeId, "nodes", AiWorkflowCompileCodes.MacroScopeInvalid,
                $"子图必须有且仅有一个入口（无入边的子节点），当前 {entries.Count} 个"));
            return;
        }

        if (!innerEdges.Any(edge => edge.From == entries[0].NodeId))
        {
            issues.Add(Issue(entries[0].NodeId, "edges", AiWorkflowCompileCodes.MacroScopeInvalid,
                "子图入口没有任何出边，子图无法推进"));
        }

        var exits = children.Where(child => !innerEdges.Any(edge => edge.From == child.NodeId)).ToList();
        if (exits.Count == 0)
        {
            issues.Add(Issue(macro.NodeId, "nodes", AiWorkflowCompileCodes.MacroScopeInvalid,
                "子图必须至少有一个出口（无出边的子节点）"));
        }

        var reachable = new HashSet<string>(StringComparer.Ordinal) { entries[0].NodeId };
        var queue = new Queue<string>();
        queue.Enqueue(entries[0].NodeId);
        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            foreach (var edge in innerEdges.Where(edge => edge.From == current))
            {
                if (reachable.Add(edge.To))
                {
                    queue.Enqueue(edge.To);
                }
            }
        }

        foreach (var child in children.Where(child => !reachable.Contains(child.NodeId)))
        {
            issues.Add(Issue(child.NodeId, "nodes", AiWorkflowCompileCodes.MacroScopeInvalid,
                $"子图节点不可达（从入口 {entries[0].NodeId} 出发）：{child.NodeId}"));
        }

        if (macro.Type == AiNodeTypes.Loop)
        {
            ValidateLoopTermination(macro, issues);
        }
    }

    private void ValidateLoopTermination(AiCompiledNode macro, List<AiOrchestrationCompileIssue> issues)
    {
        var parameters = macro.Params is { ValueKind: JsonValueKind.Object } value ? value : (JsonElement?)null;
        var hasIterations = parameters?.TryGetProperty("iterations", out _) == true;
        var hasWhile = parameters?.TryGetProperty("while", out _) == true;
        var hasItems = parameters?.TryGetProperty("itemsTemplate", out _) == true;
        if (!hasIterations && !hasWhile && !hasItems)
        {
            issues.Add(Issue(macro.NodeId, "params", AiWorkflowCompileCodes.MacroTerminationMissing,
                "Loop 缺少终止条件：iterations / while / itemsTemplate 至少声明其一"));
        }

        if (parameters?.TryGetProperty("maxIterations", out var max) == true
            && max.ValueKind == JsonValueKind.Number
            && max.TryGetInt32(out var limit)
            && limit > orchestrationOptions.CurrentValue.MaxLoopIterations)
        {
            issues.Add(Issue(macro.NodeId, "params.maxIterations", AiWorkflowCompileCodes.NodeParamRange,
                $"maxIterations 不得超过部署上限 {orchestrationOptions.CurrentValue.MaxLoopIterations}"));
        }
    }

    private static void ValidateBegin(Dictionary<string, AiCompiledNode> nodes, IReadOnlyList<AiCompiledEdge> edges,
        List<AiOrchestrationCompileIssue> issues)
    {
        var begins = nodes.Values.Where(static node => node.Type == AiNodeTypes.Begin
                                                    && node.ParentId is null).ToArray();
        if (begins.Length == 0)
        {
            issues.Add(Issue(string.Empty, "nodes", AiWorkflowCompileCodes.BeginMissing, "编排图缺少唯一 Begin 节点"));
            return;
        }

        if (begins.Length > 1)
        {
            issues.Add(Issue(begins[1].NodeId, "type", AiWorkflowCompileCodes.BeginMissing,
                $"编排图存在多个 Begin 节点：{string.Join(", ", begins.Select(static node => node.NodeId))}"));
        }

        foreach (var edge in edges.Where(edge => nodes.TryGetValue(edge.To, out var node)
                     && node.Type == AiNodeTypes.Begin))
        {
            issues.Add(Issue(edge.To, "edges", AiWorkflowCompileCodes.BeginHasIncoming,
                $"Begin 节点不得存在入边：{edge.From} → {edge.To}"));
        }
    }

    private static void ValidateBranches(Dictionary<string, AiCompiledNode> nodes,
        IReadOnlyList<AiCompiledEdge> edges, IReadOnlySet<string> allowedRoots,
        List<AiOrchestrationCompileIssue> issues)
    {
        foreach (var node in nodes.Values.Where(static node => AiGateConditions.IsGate(node.Type)))
        {
            if (!edges.Any(edge => edge.From == node.NodeId))
            {
                issues.Add(Issue(node.NodeId, "edges", AiWorkflowCompileCodes.BranchGateInvalid,
                    "分支门必须至少有一条出边"));
            }
        }

        foreach (var group in edges.GroupBy(static edge => edge.From, StringComparer.Ordinal))
        {
            if (!nodes.TryGetValue(group.Key, out var node))
            {
                continue;
            }

            var branchEdges = group.Where(static edge => edge.Kind == AiEdgeKinds.Branch).ToArray();
            if (AiGateConditions.IsGate(node.Type))
            {
                if (!group.Any())
                {
                    issues.Add(Issue(node.NodeId, "edges", AiWorkflowCompileCodes.BranchGateInvalid,
                        "分支门必须至少有一条出边"));
                }

                if (group.Any(static edge => edge.Kind != AiEdgeKinds.Branch))
                {
                    issues.Add(Issue(node.NodeId, "edges", AiWorkflowCompileCodes.BranchGateInvalid,
                        "分支门的出边必须全部声明为 branch 语义"));
                }

                var defaultEdges = branchEdges.Count(static edge => string.IsNullOrEmpty(edge.Condition));
                if (defaultEdges > 1)
                {
                    issues.Add(Issue(node.NodeId, "edges", AiWorkflowCompileCodes.BranchGateInvalid,
                        "分支门最多只能有一条无条件默认边"));
                }

                foreach (var edge in branchEdges)
                {
                    if (string.IsNullOrEmpty(edge.Condition))
                    {
                        continue;
                    }

                    if (node.Type == AiNodeTypes.Condition)
                    {
                        ValidateCondition(edge.Condition, node.NodeId, $"edges[{edge.From}->{edge.To}]",
                            WithInputMapRoots(node, allowedRoots), issues);
                    }
                    else
                    {
                        ValidateGateCondition(node, edge, $"edges[{edge.From}->{edge.To}]", issues);
                    }
                }

                continue;
            }

            foreach (var edge in branchEdges)
            {
                issues.Add(Issue(node.NodeId, "edges", AiWorkflowCompileCodes.BranchGateInvalid,
                    $"只有分支门（Condition/Switch/Categorize/Scored）可以声明 branch 出边，{node.Type} 节点非法"));
            }
        }
    }

    private static void ValidateGateCondition(AiCompiledNode node, AiCompiledEdge edge, string field,
        List<AiOrchestrationCompileIssue> issues)
    {
        var valid = node.Type switch
        {
            AiNodeTypes.Switch => AiGateConditions.TryParseEquality(edge.Condition, out _),
            AiNodeTypes.Categorize => AiGateConditions.TryParseKeyword(edge.Condition, out _),
            AiNodeTypes.Scored => AiGateConditions.TryParseBand(edge.Condition, out _, out _),
            _ => true
        };

        if (!valid)
        {
            issues.Add(Issue(node.NodeId, field, AiWorkflowCompileCodes.GateConditionSyntax,
                $"{node.Type} 条件语法非法：{edge.Condition}"));
        }
    }

    private static void ValidateCondition(string condition, string nodeId, string field, IReadOnlySet<string> allowedRoots,
        List<AiOrchestrationCompileIssue> issues)
    {
        var parser = new AiExpressionParser(condition, AiWorkflowCompileCodes.ConditionSyntax);
        AiExpressionNode parsed;
        try
        {
            parsed = parser.Parse();
        }
        catch (AiExpressionException exception)
        {
            issues.Add(Issue(nodeId, field, exception.Code, exception.Message));
            return;
        }

        var (roots, functions) = AiExpressionEvaluator.CollectReferences(parsed);
        foreach (var function in functions)
        {
            if (!AiExpressionFunctions.Names.Contains(function, StringComparer.OrdinalIgnoreCase))
            {
                issues.Add(Issue(nodeId, field, AiWorkflowCompileCodes.ConditionReferenceUnknown,
                    $"条件引用了未声明的只读函数：{function}"));
            }
        }

        foreach (var root in roots)
        {
            if (!allowedRoots.Contains(root))
            {
                issues.Add(Issue(nodeId, field, AiWorkflowCompileCodes.ConditionReferenceUnknown,
                    $"条件引用了未知变量或节点输出：{root}"));
            }
        }
    }

    private static void ValidateReachabilityAndCycles(Dictionary<string, AiCompiledNode> nodes,
        IReadOnlyList<AiCompiledEdge> edges, List<AiOrchestrationCompileIssue> issues)
    {
        var begin = nodes.Values.FirstOrDefault(static node => node.Type == AiNodeTypes.Begin
                                                            && node.ParentId is null);
        if (begin is not null)
        {
            var reachable = new HashSet<string>(StringComparer.Ordinal) { begin.NodeId };
            var queue = new Queue<string>();
            queue.Enqueue(begin.NodeId);
            while (queue.Count > 0)
            {
                var current = queue.Dequeue();
                foreach (var edge in edges.Where(edge => edge.From == current
                                                         && nodes[edge.To].ParentId is null))
                {
                    if (reachable.Add(edge.To))
                    {
                        queue.Enqueue(edge.To);
                    }
                }
            }

            foreach (var node in nodes.Values.Where(node => node.ParentId is null
                                                          && !reachable.Contains(node.NodeId)))
            {
                issues.Add(Issue(node.NodeId, "nodes", AiWorkflowCompileCodes.NodeUnreachable,
                    $"节点不可达：{node.NodeId}"));
            }
        }

        // Kahn 拓扑排序按作用域分别检测：顶层图与每个子图都必须是 DAG；
        // Loop 的「回路」由宏的迭代语义承载，而不是靠图上的环。
        foreach (var scope in nodes.Values.Select(static node => node.ParentId).Distinct(StringComparer.Ordinal))
        {
            var members = nodes.Values.Where(node => string.Equals(node.ParentId, scope, StringComparison.Ordinal))
                .ToList();
            if (members.Count == 0)
            {
                continue;
            }

            var memberIds = members.Select(static node => node.NodeId).ToHashSet(StringComparer.Ordinal);
            var innerEdges = edges.Where(edge => memberIds.Contains(edge.From) && memberIds.Contains(edge.To))
                .ToList();
            var indegree = members.ToDictionary(static node => node.NodeId, _ => 0, StringComparer.Ordinal);
            foreach (var edge in innerEdges)
            {
                indegree[edge.To]++;
            }

            var pending = new Queue<string>(members.Select(static node => node.NodeId).Where(id => indegree[id] == 0));
            var visited = 0;
            while (pending.Count > 0)
            {
                var current = pending.Dequeue();
                visited++;
                foreach (var edge in innerEdges.Where(edge => edge.From == current))
                {
                    indegree[edge.To]--;
                    if (indegree[edge.To] == 0)
                    {
                        pending.Enqueue(edge.To);
                    }
                }
            }

            if (visited < members.Count)
            {
                var cyclic = members.Select(static node => node.NodeId).First(id => indegree[id] > 0);
                var scopeName = scope is null ? "顶层图" : $"子图 {scope}";
                issues.Add(Issue(cyclic, "edges", AiWorkflowCompileCodes.GraphCycle,
                    $"{scopeName}存在静态环：Loop 的有界迭代不得依赖图上的环"));
            }
        }
    }

    private static void ValidateTerminals(Dictionary<string, AiCompiledNode> nodes,
        IReadOnlyList<AiCompiledEdge> edges, List<AiOrchestrationCompileIssue> issues)
    {
        var rootNodes = nodes.Values.Where(static node => node.ParentId is null).ToList();
        var rootIds = rootNodes.Select(static node => node.NodeId).ToHashSet(StringComparer.Ordinal);
        if (rootNodes.Count > 0 && rootNodes.All(node => edges.Any(edge => edge.From == node.NodeId
                                                                        && rootIds.Contains(edge.To))))
        {
            issues.Add(Issue(string.Empty, "nodes", AiWorkflowCompileCodes.TerminalMissing,
                "编排图没有任何终态节点（顶层所有节点都有出边）"));
        }

        foreach (var node in nodes.Values)
        {
            var declaresTerminal = node.Params is { ValueKind: JsonValueKind.Object } parameters
                                   && parameters.TryGetProperty("terminal", out var flag)
                                   && flag.ValueKind is JsonValueKind.True;
            if (!declaresTerminal)
            {
                continue;
            }

            if (edges.Any(edge => edge.From == node.NodeId))
            {
                issues.Add(Issue(node.NodeId, "params.terminal", AiWorkflowCompileCodes.TerminalHasOutgoing,
                    $"节点声明 terminal=true 但仍存在出边：{node.NodeId}"));
            }
        }
    }

    private static void ValidateFanPairing(IReadOnlyList<AiCompiledEdge> edges,
        List<AiOrchestrationCompileIssue> issues)
    {
        var outgoingBySource = edges.GroupBy(static edge => edge.From, StringComparer.Ordinal)
            .ToDictionary(static group => group.Key, static group => group.ToList(), StringComparer.Ordinal);
        var incomingByTarget = edges.GroupBy(static edge => edge.To, StringComparer.Ordinal)
            .ToDictionary(static group => group.Key, static group => group.ToList(), StringComparer.Ordinal);

        foreach (var edge in edges)
        {
            if (edge.Kind == AiEdgeKinds.FanIn)
            {
                // fan_in 的起点必须是 fan_out 的落点，两者在同一段并行分支上闭环
                var sourceHasFanOut = incomingByTarget.TryGetValue(edge.From, out var sourceIn)
                                      && sourceIn.Any(static candidate => candidate.Kind == AiEdgeKinds.FanOut);
                if (!sourceHasFanOut)
                {
                    issues.Add(Issue(edge.From, "edges", AiWorkflowCompileCodes.FanInUnpaired,
                        $"fan_in 边缺少配对的 fan_out 来源：{edge.From} → {edge.To}"));
                }
            }

            if (edge.Kind != AiEdgeKinds.FanOut)
            {
                continue;
            }

            // 配对口径：fan_out 的落点必须以 fan_in 边收尾（分支汇入屏障），否则视为未配对
            var targetHasFanIn = outgoingBySource.TryGetValue(edge.To, out var targetOut)
                                  && targetOut.Any(static candidate => candidate.Kind == AiEdgeKinds.FanIn);
            if (!targetHasFanIn)
            {
                issues.Add(Issue(edge.From, "edges", AiWorkflowCompileCodes.FanOutUnpaired,
                    $"fan_out 边缺少配对的 fan_in 汇合：{edge.From} → {edge.To}"));
            }

            if (outgoingBySource.TryGetValue(edge.From, out var fanOutSource)
                && fanOutSource.Count < 2)
            {
                issues.Add(Issue(edge.From, "edges", AiWorkflowCompileCodes.FanOutUnpaired,
                    $"fan_out 源节点出边不足两条，无法构成并行扇出：{edge.From}"));
            }
        }
    }

    /// <summary>读取节点 <c>params.inputMap</c> 的别名集合；非对象或空对象按未声明处理。</summary>
    private static HashSet<string> InputMapAliases(AiCompiledNode node)
    {
        var aliases = new HashSet<string>(StringComparer.Ordinal);
        if (node.Params is { ValueKind: JsonValueKind.Object } parameters
            && parameters.TryGetProperty("inputMap", out var map)
            && map.ValueKind == JsonValueKind.Object)
        {
            foreach (var entry in map.EnumerateObject())
            {
                aliases.Add(entry.Name);
            }
        }

        return aliases;
    }

    /// <summary>
    /// 全节点校验 <c>inputMap</c>：别名格式/保留根冲突与非直接上游引用。
    /// 放在 <see cref="ValidateInputRules"/> 前单独执行，保证单入边节点与非消费型节点同样覆盖。
    /// </summary>
    private static void ValidateInputMaps(Dictionary<string, AiCompiledNode> nodes,
        IReadOnlyList<AiCompiledEdge> edges, List<AiOrchestrationCompileIssue> issues)
    {
        foreach (var node in nodes.Values)
        {
            if (node.Params is not { ValueKind: JsonValueKind.Object } parameters
                || !parameters.TryGetProperty("inputMap", out var map)
                || map.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var directUpstreams = new HashSet<string>(
                edges.Where(edge => string.Equals(edge.To, node.NodeId, StringComparison.Ordinal))
                    .Select(static edge => edge.From),
                StringComparer.Ordinal);
            var badAliasReported = false;
            var unknownUpstreamReported = false;

            foreach (var entry in map.EnumerateObject())
            {
                if ((!NodeIdPattern.IsMatch(entry.Name) || ReservedRoots.Contains(entry.Name)) && !badAliasReported)
                {
                    badAliasReported = true;
                    issues.Add(Issue(node.NodeId, "params.inputMap", AiWorkflowCompileCodes.DataFromConflict,
                        $"inputMap 别名非法或与保留根冲突：{entry.Name}"));
                }

                var upstream = entry.Value.ValueKind == JsonValueKind.String ? entry.Value.GetString() : null;
                if ((upstream is null || !directUpstreams.Contains(upstream)) && !unknownUpstreamReported)
                {
                    unknownUpstreamReported = true;
                    issues.Add(Issue(node.NodeId, "params.inputMap", AiWorkflowCompileCodes.DataFromUnknown,
                        $"inputMap 指向的上游不在该节点直接入边集合中：{upstream ?? entry.Value.GetRawText()}"));
                }
            }
        }
    }

    /// <summary>构造节点级模板根集合：在全局根之上追加本节点 inputMap 声明的别名。</summary>
    private static IReadOnlySet<string> WithInputMapRoots(AiCompiledNode node, IReadOnlySet<string> allowedRoots)
    {
        var aliases = InputMapAliases(node);
        if (aliases.Count == 0)
        {
            return allowedRoots;
        }

        var roots = new HashSet<string>(allowedRoots, StringComparer.Ordinal);
        foreach (var alias in aliases)
        {
            roots.Add(alias);
        }

        return roots;
    }

    private static void ValidateInputRules(Dictionary<string, AiCompiledNode> nodes,
        IReadOnlyList<AiCompiledEdge> edges, List<AiOrchestrationCompileIssue> issues)
    {
        foreach (var group in edges.GroupBy(static edge => edge.To, StringComparer.Ordinal))
        {
            if (!nodes.TryGetValue(group.Key, out var node) || group.Count() < 2)
            {
                continue;
            }

            var incoming = group.ToList();
            var declaredSources = incoming
                .Where(static edge => !string.IsNullOrEmpty(edge.DataFrom))
                .Select(static edge => edge.DataFrom!)
                .Distinct(StringComparer.Ordinal)
                .ToArray();

            foreach (var edge in incoming.Where(static edge => !string.IsNullOrEmpty(edge.DataFrom)))
            {
                if (!incoming.Any(candidate => string.Equals(candidate.From, edge.DataFrom, StringComparison.Ordinal)))
                {
                    issues.Add(Issue(node.NodeId, "edges.dataFrom", AiWorkflowCompileCodes.DataFromUnknown,
                        $"dataFrom 指向的上游不在该节点入边集合中：{edge.DataFrom}"));
                }
            }

            var aliases = InputMapAliases(node);
            var hasInputMap = aliases.Count > 0;

            if (declaredSources.Length > 1)
            {
                issues.Add(Issue(node.NodeId, "edges.dataFrom", AiWorkflowCompileCodes.DataFromConflict,
                    $"多条入边分别声明了不同 dataFrom，取值冲突：{string.Join(", ", declaredSources)}"));
                continue;
            }

            if (declaredSources.Length == 1 && hasInputMap)
            {
                issues.Add(Issue(node.NodeId, "params.inputMap", AiWorkflowCompileCodes.DataFromConflict,
                    "同时声明了 dataFrom 与 inputMap，取值规则冲突"));
                continue;
            }

            if (declaredSources.Length == 0 && hasInputMap)
            {
                continue;
            }

            if (declaredSources.Length == 0 && DataConsumingTypes.Contains(node.Type))
            {
                issues.Add(Issue(node.NodeId, "edges", AiWorkflowCompileCodes.InputRuleMissing,
                    $"节点有 {incoming.Count} 条入边但未声明 dataFrom/inputMap，无法确定数据依赖"));
            }
        }
    }

    private static void ValidateParamTemplates(Dictionary<string, AiCompiledNode> nodes,
        IReadOnlySet<string> allowedRoots, List<AiOrchestrationCompileIssue> issues)
    {
        foreach (var node in nodes.Values)
        {
            if (node.Params is not { ValueKind: JsonValueKind.Object } parameters)
            {
                continue;
            }

            var roots = WithInputMapRoots(node, allowedRoots);
            foreach (var property in parameters.EnumerateObject())
            {
                WalkStrings(property.Value, node.NodeId, $"params.{property.Name}", roots, issues);
            }
        }
    }

    private static void WalkStrings(JsonElement value, string nodeId, string path, IReadOnlySet<string> allowedRoots,
        List<AiOrchestrationCompileIssue> issues)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.String:
                ValidateTemplate(value.GetString(), nodeId, path, allowedRoots, issues);
                break;
            case JsonValueKind.Array:
                foreach (var item in value.EnumerateArray())
                {
                    WalkStrings(item, nodeId, path, allowedRoots, issues);
                }

                break;
            case JsonValueKind.Object:
                foreach (var child in value.EnumerateObject())
                {
                    WalkStrings(child.Value, nodeId, $"{path}.{child.Name}", allowedRoots, issues);
                }

                break;
        }
    }

    private static void ValidateTemplate(string? text, string nodeId, string path, IReadOnlySet<string> allowedRoots,
        List<AiOrchestrationCompileIssue> issues)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        var index = 0;
        while (index < text.Length)
        {
            var open = text.IndexOf("{{", index, StringComparison.Ordinal);
            if (open < 0)
            {
                return;
            }

            var close = text.IndexOf("}}", open + 2, StringComparison.Ordinal);
            if (close < 0)
            {
                issues.Add(Issue(nodeId, path, AiWorkflowCompileCodes.TemplateReferenceUnknown,
                    "模板存在未闭合占位（缺少 }}），已拒绝保存"));
                return;
            }

            var inner = text.Substring(open + 2, close - open - 2).Trim();
            if (inner.Length > 0)
            {
                var parser = new AiExpressionParser(inner, AiWorkflowCompileCodes.TemplateReferenceUnknown);
                try
                {
                    var parsed = parser.Parse();
                    var (roots, functions) = AiExpressionEvaluator.CollectReferences(parsed);
                    foreach (var function in functions)
                    {
                        if (!AiExpressionFunctions.Names.Contains(function, StringComparer.OrdinalIgnoreCase))
                        {
                            issues.Add(Issue(nodeId, path, AiWorkflowCompileCodes.TemplateReferenceUnknown,
                                $"模板引用了未声明的只读函数：{function}"));
                        }
                    }

                    foreach (var root in roots)
                    {
                        if (!allowedRoots.Contains(root))
                        {
                            issues.Add(Issue(nodeId, path, AiWorkflowCompileCodes.TemplateReferenceUnknown,
                                $"模板引用了未知变量或节点输出：{root}"));
                        }
                    }
                }
                catch (AiExpressionException exception)
                {
                    issues.Add(Issue(nodeId, path, exception.Code, exception.Message));
                }
            }

            index = close + 2;
        }
    }

    /// <summary>
    /// retryOn 的条数约束（1~2）与 retryPolicy 适用节点类型不在 JSON Schema 子集内，由本方法补验；
    /// retryPolicy 非空但 retryOn 缺省按默认两者处理（合法）。
    /// </summary>
    private static void ValidateRetryPolicies(IEnumerable<AiCompiledNode> nodes,
        List<AiOrchestrationCompileIssue> issues)
    {
        foreach (var node in nodes)
        {
            if (node.Params is not { ValueKind: JsonValueKind.Object } parameters
                || !parameters.TryGetProperty("retryPolicy", out var policy)
                || policy.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            {
                continue;
            }

            var allowWriteTools = node.Type == AiNodeTypes.Agent
                && parameters.TryGetProperty("allowWriteTools", out var flag)
                && flag.ValueKind == JsonValueKind.True;
            if (!RetryPolicy.IsNodeTypeAllowed(node.Type) || allowWriteTools)
            {
                issues.Add(Issue(node.NodeId, "params.retryPolicy", NodeRetryNotAllowed,
                    $"节点类型 {node.Type} 不允许配置 retryPolicy（仅 LLM、只读 Agent 与 Retrieval 支持，含写工具 Agent 禁止）"));
                continue;
            }

            if (policy.ValueKind != JsonValueKind.Object
                || !policy.TryGetProperty("retryOn", out var retryOn)
                || retryOn.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            {
                continue;
            }

            var valid = retryOn.ValueKind == JsonValueKind.Array
                && retryOn.GetArrayLength() is >= 1 and <= 2
                && retryOn.EnumerateArray().All(static item => item.ValueKind == JsonValueKind.String
                    && item.GetString() is { } code && RetryPolicy.AllowedRetryCodes.Contains(code));
            if (!valid)
            {
                issues.Add(Issue(node.NodeId, "params.retryPolicy.retryOn", AiWorkflowCompileCodes.NodeParamRange,
                    "retryOn 必须是非空数组（最多 2 项），元素仅限 NODE_TIMEOUT 或 NODE_FAILED"));
            }
        }
    }

    private static string ToParamField(string path) => path switch
    {
        "$" => "params",
        _ when path.StartsWith("$.", StringComparison.Ordinal) => "params." + path[2..],
        _ => "params." + path.TrimStart('$')
    };

    private static string MapParamCode(string code) => code switch
    {
        AiNodeParamIssueCodes.Required => AiWorkflowCompileCodes.NodeParamRequired,
        AiNodeParamIssueCodes.Unknown => AiWorkflowCompileCodes.NodeParamUnknown,
        AiNodeParamIssueCodes.Type => AiWorkflowCompileCodes.NodeParamType,
        _ => AiWorkflowCompileCodes.NodeParamRange
    };

    private static AiOrchestrationCompileIssue Issue(string nodeId, string field, string code, string message)
        => new(nodeId ?? string.Empty, field, code, message);

    private static AiOrchestrationCompileResult Failure(List<AiOrchestrationCompileIssue> issues, int schemaVersion)
        => new(false,
            issues.OrderBy(static issue => issue.NodeId, StringComparer.Ordinal)
                .ThenBy(static issue => issue.Field, StringComparer.Ordinal)
                .ThenBy(static issue => issue.Code, StringComparer.Ordinal)
                .ToList(),
            null,
            schemaVersion,
            AiWorkflowDslCodec.CompilerVersion);
}
