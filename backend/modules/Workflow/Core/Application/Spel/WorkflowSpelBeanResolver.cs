using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Application.Spel;

/// <summary>
/// 基于实例清单的 SpEL Bean 解析器（源端 <c>BeanResolver</c> / Spring 容器的等价物）：
/// 模块装配时注入全部 <see cref="IWorkflowSpelBean"/>，运行期按名查找。
/// 名称缺失或重复在构造期直接失败（源端 Spring 同样拒绝重名 bean）。
/// 放在应用层而非领域层：领域表达式求值只依赖 <see cref="IWorkflowSpelBeanResolver"/> 端口。
/// </summary>
public sealed class WorkflowSpelBeanResolver : IWorkflowSpelBeanResolver
{
    private readonly Dictionary<string, object> _beans = new(StringComparer.Ordinal);

    public WorkflowSpelBeanResolver(IEnumerable<IWorkflowSpelBean> beans)
    {
        foreach (var bean in beans)
        {
            var name = bean.Name?.Trim();
            if (string.IsNullOrEmpty(name))
            {
                throw new InvalidOperationException($"SpEL Bean[{bean.GetType().FullName}]未声明名称");
            }
            if (!_beans.TryAdd(name, bean))
            {
                throw new InvalidOperationException($"SpEL Bean 名称重复[{name}]，请检查模块装配");
            }
        }
    }

    public object? Resolve(string name) => _beans.GetValueOrDefault(name);

    /// <summary>已注册 Bean 名称（设计器下拉/诊断用）</summary>
    public IReadOnlyList<string> Names
        => _beans.Keys.OrderBy(name => name, StringComparer.Ordinal).ToList();
}
