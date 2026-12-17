using MudAdmin.Modules.Workflow.Domain.Conditions;

namespace MudAdmin.Modules.Workflow.Domain;

/// <summary>
/// 表达式求值公共门面：把条件 DSL、纯布尔表达式、赋值模板与保存期校验委托给
/// <c>Domain/Conditions</c> 下的单一职责协作者，自身只保留稳定入口与异常契约。
/// <para>
/// ① 内置条件 DSL：<c>&lt;type&gt;@@&lt;变量&gt;|&lt;值&gt;</c>，type ∈ eq/ne/gt/ge/lt/le/like/notLike；
/// ② spel/snel/default 前缀：按基础布尔表达式求值（比较、逻辑、括号、字符串/数字/布尔字面量）；
/// ③ <c>#{@bean.method(...)}</c>：经 <see cref="IWorkflowSpelBeanResolver"/> 调用注册 Bean（源 SpEL BeanResolver）；
/// ④ <c>${变量}</c> 在办理人/监听器场景按变量取值（源 <c>DefaultHandlerStrategy</c>），
///    在条件/票签场景按表达式求值（源 <c>ConditionStrategyDefault</c>）。
/// 条件为空视为通过（源端空条件分支默认执行）；求值异常一律抛业务异常，避免静默走错分支。
/// </para>
/// </summary>
public static class WorkflowCondition
{
    /// <summary>求值条件；condition 为空返回 true</summary>
    public static bool Evaluate(string? condition, IReadOnlyDictionary<string, object?>? variables)
        => Evaluate(condition, variables, null);

    /// <summary>求值条件（带 SpEL Bean 解析器）；condition 为空返回 true</summary>
    public static bool Evaluate(string? condition, IReadOnlyDictionary<string, object?>? variables,
        IWorkflowSpelBeanResolver? beans)
        => WorkflowConditionDsl.Evaluate(condition, variables, beans);

    /// <summary>求值纯布尔表达式（票签表达式策略与无前缀条件复用）</summary>
    public static bool EvaluateExpression(string? expression, IReadOnlyDictionary<string, object?>? variables)
        => EvaluateExpression(expression, variables, null);

    /// <summary>求值纯布尔表达式（${} / #{} 包裹按表达式求值）</summary>
    public static bool EvaluateExpression(string? expression, IReadOnlyDictionary<string, object?>? variables,
        IWorkflowSpelBeanResolver? beans)
        => WorkflowConditionValueConverter.EvaluateBoolean(expression, variables, beans);

    /// <summary>
    /// 办理人/监听器表达式求值（模板语义，源 <c>HandlerStrategySpel</c> / <c>ListenerStrategySpel</c>）：
    /// <c>${变量}</c> 取变量值、<c>#{表达式}</c> 求表达式，多段模板拼接为字符串；
    /// 无包裹文本按表达式解析（纯数字/变量/Bean 调用）。
    /// </summary>
    public static object? EvaluateTemplate(string? expression, IReadOnlyDictionary<string, object?>? variables,
        IWorkflowSpelBeanResolver? beans = null)
        => WorkflowConditionTemplate.EvaluateTemplate(expression, variables, beans);

    /// <summary>
    /// 保存期语法校验（不要求变量存在，只校验是否落在受支持语法子集内）：
    /// 条件 DSL 的 <c>类型@@变量|值</c> 形态、spel/snel/default 与纯布尔表达式的词法与语法。
    /// 校验失败抛 <see cref="DomainException"/>，由设计器保存直接反馈给配置人。
    /// </summary>
    public static void Validate(string? condition)
        => WorkflowConditionSyntaxValidator.Validate(condition);

    /// <summary>复用运行期解析器提取静态校验信息，不执行 Bean 或访问外部来源。</summary>
    internal static WorkflowConditionExpressionAnalysis AnalyzeExpression(string? expression)
        => WorkflowConditionSyntaxValidator.AnalyzeExpression(expression);

    /// <summary>校验布尔表达式语法（无变量上下文，Bean 与比较只做语法解析不做求值）</summary>
    public static void ValidateExpression(string? expression)
        => WorkflowConditionSyntaxValidator.ValidateExpression(expression);

    /// <summary>
    /// 校验赋值模板语法（<see cref="EvaluateTemplate"/> 的保存期口径）：
    /// <c>${变量}</c>、<c>#{表达式}</c>、混合模板与纯表达式均需非空且语法合法。
    /// </summary>
    public static void ValidateTemplate(string? expression)
        => WorkflowConditionSyntaxValidator.ValidateTemplate(expression);

    /// <summary>剥离 ${...} / #{...} 包裹（源端 default 策略即 ${flag == 5} 形式）</summary>
    public static string Unwrap(string expression)
        => WorkflowConditionTemplate.Unwrap(expression);

    /// <summary>
    /// 公式表达式求值（表单 calculate 复用同一 AST）：返回算术/字符串/布尔结果，
    /// 引用缺失的变量求值为 null，由调用方决定是否跳过。
    /// </summary>
    public static object? EvaluateValue(string? expression, IReadOnlyDictionary<string, object?>? variables,
        IWorkflowSpelBeanResolver? beans = null)
    {
        if (string.IsNullOrWhiteSpace(expression))
        {
            throw new DomainException("公式表达式不能为空");
        }
        return WorkflowConditionValueConverter.ParseValue(WorkflowConditionTemplate.Unwrap(expression.Trim()),
            variables, beans);
    }

    /// <summary>
    /// 提取表达式引用的变量名（函数名、字面量、Bean 调用与保留字除外），供公式引用/循环校验。
    /// </summary>
    public static IReadOnlySet<string> ExtractReferences(string? expression)
        => WorkflowConditionReferenceExtractor.ExtractReferences(expression);

    /// <summary>表达式支持的函数名（保存期白名单与共享清单锁定）</summary>
    public static IReadOnlySet<string> SupportedFunctions => WorkflowConditionValueConverter.FunctionNames;
}

