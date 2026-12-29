using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiOrchestration.Components;
using MudAdmin.Modules.AiOrchestration.Compile.Rules;
using MudAdmin.Modules.AiOrchestration.Dsl;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiOrchestration.Compile;

/// <summary>
/// 编排编译器：保存/发布的唯一权威校验。
/// 本类只做规则链装配与结果收口；校验维度按领域拆分到 <c>Rules/</c>（节点身份、边、变量、作用域、
/// 拓扑、分支门、输入绑定、模板引用、重试策略），规则间通过 <see cref="CompileContext"/> 交换数据，
/// 图可达性统一由 <see cref="GraphReachability"/> 承担。本编译器只做静态校验，不执行任何节点副作用。
/// </summary>
public sealed partial class AiWorkflowCompiler : IAiWorkflowCompilePort
{
    private readonly IAiNodeComponentRegistry _components;
    private readonly IOptionsMonitor<AiSandboxOptions> _sandboxOptions;
    private readonly IOptionsMonitor<AiOrchestrationOptions> _orchestrationOptions;

    public AiWorkflowCompiler(IAiNodeComponentRegistry components,
        IOptionsMonitor<AiSandboxOptions> sandboxOptions,
        IOptionsMonitor<AiOrchestrationOptions> orchestrationOptions)
    {
        _components = components ?? throw new ArgumentNullException(nameof(components));
        _sandboxOptions = sandboxOptions ?? throw new ArgumentNullException(nameof(sandboxOptions));
        _orchestrationOptions = orchestrationOptions ?? throw new ArgumentNullException(nameof(orchestrationOptions));
    }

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
        var context = new CompileContext(normalized);

        if (normalized.SchemaVersion != AiWorkflowDsl.SupportedSchemaVersion)
        {
            context.Issues.Add(Issue(string.Empty, "schemaVersion", AiWorkflowCompileCodes.SchemaVersionUnsupported,
                $"不支持的 schemaVersion：{normalized.SchemaVersion}（当前支持 {AiWorkflowDsl.SupportedSchemaVersion}）"));
        }

        if (normalized.Nodes.Count == 0)
        {
            context.Issues.Add(Issue(string.Empty, "nodes", AiWorkflowCompileCodes.DslInvalid, "编排图必须至少包含一个节点"));
            return Failure(context.Issues, normalized.SchemaVersion);
        }

        // 总闸关闭时运行期必然拒绝，发布前即给出可见问题，避免管理端误以为已可运行
        if (!_orchestrationOptions.CurrentValue.Enabled)
        {
            context.Issues.Add(Issue(string.Empty, "orchestration", AiWorkflowCompileCodes.OrchestrationDisabled,
                "编排引擎总闸已关闭（Ai:Orchestration:Enabled=false），无法发布编排图，请联系管理员开启"));
        }

        // 先产出节点/边/变量，再据其构造表达式可见根，最后跑语义类规则
        foreach (var rule in CreatePopulationRules())
        {
            rule.Validate(context);
        }

        context.AllowedRoots = BuildAllowedRoots(context.Nodes.Keys, context.Variables.Keys);

        foreach (var rule in CreateSemanticRules())
        {
            rule.Validate(context);
        }

        if (context.Issues.Count > 0)
        {
            return Failure(context.Issues, normalized.SchemaVersion);
        }

        var begin = context.Nodes.Values.First(static node => node.Type == AiNodeTypes.Begin
                                                         && node.ParentId is null);
        var terminals = context.Nodes.Values
            .Where(node => node.ParentId is null && !context.Edges.Any(edge => edge.From == node.NodeId))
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

    /// <summary>产物型规则：节点身份、边语义、变量声明，为后续规则提供编译产物。</summary>
    private List<IAiCompileRule> CreatePopulationRules() =>
    [
        new NodeIdentityRule(_components, _sandboxOptions),
        new EdgeRule(),
        new VariableRule(),
    ];

    /// <summary>语义型规则：作用域、拓扑、分支门、输入绑定、模板引用、重试策略。</summary>
    private List<IAiCompileRule> CreateSemanticRules() =>
    [
        new ScopeRule(_orchestrationOptions),
        new TopologyRule(),
        new BranchRule(),
        new InputMapRule(),
        new InputBindingRule(),
        new TemplateReferenceRule(),
        new RetryPolicyRule(),
    ];

    private static HashSet<string> BuildAllowedRoots(IEnumerable<string> nodeIds, IEnumerable<string> variableNames)
    {
        var roots = new HashSet<string>(nodeIds, StringComparer.Ordinal);
        foreach (var name in variableNames)
        {
            roots.Add(name);
        }

        foreach (var reserved in AiCompileRuleSupport.ReservedRoots)
        {
            roots.Add(reserved);
        }

        return roots;
    }

    private static AiOrchestrationCompileIssue Issue(string nodeId, string field, string code, string message)
        => AiCompileRuleSupport.Issue(nodeId, field, code, message);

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
