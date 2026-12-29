using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiOrchestration.Dsl;

namespace MudAdmin.Modules.AiOrchestration.Compile.Rules;

/// <summary>变量声明规则：变量名非空、类型合法、初始值类型与声明一致；产出 <see cref="CompileContext.Variables"/>。</summary>
internal sealed class VariableRule : IAiCompileRule
{
    /// <inheritdoc />
    public void Validate(CompileContext context)
    {
        var variables = new Dictionary<string, AiWorkflowVariable>(StringComparer.Ordinal);
        foreach (var pair in context.Dsl.Variables ?? new Dictionary<string, AiWorkflowVariable>())
        {
            var name = pair.Key;
            if (string.IsNullOrWhiteSpace(name))
            {
                context.Issues.Add(context.Issue(string.Empty, "variables", AiWorkflowCompileCodes.VariableTypeUnknown,
                    "变量名不能为空"));
                continue;
            }

            if (!AiCompileRuleSupport.VariableTypes.Contains(pair.Value.Type))
            {
                context.Issues.Add(context.Issue(string.Empty, $"variables.{name}", AiWorkflowCompileCodes.VariableTypeUnknown,
                    $"变量 {name} 声明类型未知：{pair.Value.Type}（合法：{string.Join('/', AiCompileRuleSupport.VariableTypes)}）"));
                continue;
            }

            if (pair.Value.Value is { } value && !AiCompileRuleSupport.VariableValueTypeMatches(pair.Value.Type, value))
            {
                context.Issues.Add(context.Issue(string.Empty, $"variables.{name}.value", AiWorkflowCompileCodes.VariableTypeUnknown,
                    $"变量 {name} 的初始值类型 {value.ValueKind} 与声明类型 {pair.Value.Type} 不一致"));
            }

            variables[name] = pair.Value;
        }

        context.Variables = variables;
    }
}
