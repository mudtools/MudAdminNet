using Microsoft.Extensions.Logging.Abstractions;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Modules.Workflow.Application.Listeners;
using MudAdmin.Modules.Workflow.Application.Runtime;
using MudAdmin.Modules.Workflow.Application.Spel;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.SharedKernel.Exceptions;
using NSubstitute;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>
/// SpEL 命名 Bean
/// <c>#{@bean.method(...)}</c> 在条件/办理人/监听器三处的求值语义与内置 <c>spelRuleComponent</c>。
/// </summary>
public class WorkflowSpelBeanTests
{
    private static Dictionary<string, object?> Variables() => new(StringComparer.OrdinalIgnoreCase)
    {
        ["days"] = 3,
        ["leaveDays"] = 5,
        ["approver"] = 66L,
        ["deptId"] = 500L
    };

    private static WorkflowSpelBeanResolver Resolver(params IWorkflowSpelBean[] beans) => new(beans);

    [Fact]
    public void 注册表_按名解析且未注册返回空()
    {
        var resolver = Resolver(new CalcBean());

        Assert.IsType<CalcBean>(resolver.Resolve("calc"));
        Assert.Null(resolver.Resolve("missing"));
        Assert.Equal(["calc"], resolver.Names);
    }

    [Fact]
    public void 注册表_名称重复应拒绝()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => Resolver(new CalcBean(), new CalcBean()));

        Assert.Contains("名称重复", ex.Message);
    }

    [Fact]
    public void 条件_Bean返回布尔()
    {
        var resolver = Resolver(new CalcBean());

        Assert.True(WorkflowCondition.Evaluate("spel@@#{@calc.canApprove(#days)}", Variables(), resolver));
        Assert.False(WorkflowCondition.Evaluate("spel@@#{@calc.canApprove(#leaveDays)}", Variables(), resolver));
    }

    [Fact]
    public void 条件_Bean返回值参与比较()
    {
        var resolver = Resolver(new CalcBean());

        Assert.True(WorkflowCondition.Evaluate("spel@@#{@calc.double(#leaveDays)} > 5", Variables(), resolver));
        Assert.False(WorkflowCondition.Evaluate("spel@@#{@calc.double(#days)} > 10", Variables(), resolver));
        // 无包裹写法（源 SpEL 允许 @bean 直接出现）
        Assert.True(WorkflowCondition.Evaluate("spel@@@calc.canApprove(#days)", Variables(), resolver));
    }

    [Fact]
    public void 条件_Bean不存在应拒绝()
    {
        var ex = Assert.Throws<DomainException>(() =>
            WorkflowCondition.Evaluate("spel@@#{@missing.check(#days)}", Variables(), Resolver(new CalcBean())));

        Assert.Contains("未注册", ex.Message);
    }

    [Fact]
    public void 条件_未配置解析器应拒绝()
    {
        var ex = Assert.Throws<DomainException>(() =>
            WorkflowCondition.Evaluate("spel@@#{@calc.canApprove(#days)}", Variables()));

        Assert.Contains("未配置 SpEL Bean 解析器", ex.Message);
    }

    [Fact]
    public async Task 办理人_Bean返回值转为用户()
    {
        var service = new WorkflowAssigneeService(Substitute.For<ISystemDirectory>(), Resolver(new CalcBean()));

        // 表达式内部的逗号不应被办理人分隔符拆开
        var users = await service.ResolveAsync("#{@calc.pick(#approver, 7)}", 99, Variables());

        Assert.Equal([66L, 7L], users);
    }

    [Fact]
    public async Task 办理人_变量表达式按变量取值()
    {
        var service = new WorkflowAssigneeService(Substitute.For<ISystemDirectory>());

        var users = await service.ResolveAsync("${approver}", 99, Variables());

        Assert.Equal([66L], users);
    }

    [Fact]
    public async Task 办理人_表达式为空结果应拒绝()
    {
        var service = new WorkflowAssigneeService(Substitute.For<ISystemDirectory>());

        var ex = await Assert.ThrowsAsync<DomainException>(() => service.ResolveAsync("${missing}", 99, Variables()));
        Assert.Contains("未解析到用户", ex.Message);
    }

    [Fact]
    public async Task 内置SpelRuleComponent_应取部门负责人()
    {
        var directory = Substitute.For<ISystemDirectory>();
        directory.GetDeptLeaderId(500).Returns(106L);
        var service = new WorkflowAssigneeService(directory,
            Resolver(new SpelRuleComponentBean(directory)));

        var users = await service.ResolveAsync("#{@spelRuleComponent.selectDeptLeaderById(#deptId)}", 99,
            Variables());

        Assert.Equal([106L], users);
    }

    [Fact]
    public void 内置SpelRuleComponent_未设负责人应拒绝()
    {
        var directory = Substitute.For<ISystemDirectory>();
        var bean = new SpelRuleComponentBean(directory);

        var ex = Assert.Throws<ServiceException>(() => bean.SelectDeptLeaderById(500));
        Assert.Contains("未设置负责人", ex.Message);
    }

    [Fact]
    public async Task 监听器_表达式路径应执行Bean()
    {
        var bean = new SideEffectBean();
        var dispatcher = new WorkflowListenerDispatcher([], [], Resolver(bean),
            NullLogger<WorkflowListenerDispatcher>.Instance);
        var context = new WorkflowListenerContext
        {
            Definition = new FlowDefinition { FlowCode = "demo", FlowName = "演示流程" },
            Node = new FlowNode
            {
                NodeCode = "n1",
                NodeName = "办理节点",
                ListenerType = WorkflowListenerTypes.Create,
                ListenerPath = "#{@sideEffect.run(#listenerVariable)}"
            },
            Variables = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase) { ["days"] = 3 },
            Approvers = new Dictionary<long, List<long>>()
        };

        await dispatcher.NotifyAsync(WorkflowListenerTypes.Create, context, default);

        Assert.True(bean.Invoked);
        Assert.Same(context, bean.ListenerVariable);
    }

    [Fact]
    public void 监听器配置_表达式路径应整体保留()
    {
        var paths = WorkflowListenerConfig.Resolve("create", "#{@sideEffect.run(#listenerVariable)}", "create");

        var (path, parameters) = Assert.Single(paths);
        Assert.Equal("#{@sideEffect.run(#listenerVariable)}", path);
        Assert.Null(parameters);
    }

    /// <summary>SpEL 按实例反射调用的计算契约，实现方法必须保持实例语义。</summary>
    private interface ICalcBean
    {
        decimal Double(decimal value);

        bool CanApprove(long days);

        string Pick(long first, long second);
    }

    /// <summary>条件/办理人演示 Bean</summary>
    private sealed class CalcBean : IWorkflowSpelBean, ICalcBean
    {
        public string Name => "calc";

        public decimal Double(decimal value) => value * 2;

        public bool CanApprove(long days) => days <= 3;

        public string Pick(long first, long second) => $"{first},{second}";
    }

    /// <summary>监听器侧效 Bean（记录表达式是否被执行）</summary>
    private sealed class SideEffectBean : IWorkflowSpelBean
    {
        public string Name => "sideEffect";

        public bool Invoked { get; private set; }

        public object? ListenerVariable { get; private set; }

        public void Run(object? listenerVariable)
        {
            Invoked = true;
            ListenerVariable = listenerVariable;
        }
    }
}
