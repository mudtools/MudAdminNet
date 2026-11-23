using System.Globalization;
using System.Reflection;

namespace MudAdmin.Modules.Workflow.Domain;

/// <summary>
/// SpEL 命名 Bean（对应源端 Spring 容器 bean）：流程定义中的 <c>#{@bean.method(...)}</c>
/// 按 <see cref="Name"/> 解析到本对象，再由 <see cref="WorkflowSpelBeanInvoker"/> 反射调用方法。
/// </summary>
public interface IWorkflowSpelBean
{
    /// <summary>表达式中的 Bean 名（源端 <c>@Component("name")</c> 的名字，区分大小写）</summary>
    string Name { get; }
}

/// <summary>SpEL Bean 解析器（源端 <c>BeanResolver</c> / Spring 容器的等价物）</summary>
public interface IWorkflowSpelBeanResolver
{
    /// <summary>按名取 Bean；未注册返回 null</summary>
    object? Resolve(string name);
}

/// <summary>
/// SpEL Bean 方法调用的最小闭环（源端由 Spring SpEL 反射完成）：
/// 方法名按不区分大小写匹配（兼容定义中的 Java camelCase 与 C# PascalCase 实现），
/// 再按参数个数与参数类型转换（decimal → long/int 等）定位重载；
/// 调用异常统一转 <see cref="DomainException"/> 并保留原始文案，便于前端直接提示。
/// </summary>
public static class WorkflowSpelBeanInvoker
{
    /// <summary>调用 Bean 的 public 实例方法</summary>
    public static object? Invoke(string beanName, object bean, string methodName,
        IReadOnlyList<object?> arguments)
    {
        var candidates = bean.GetType()
            .GetMethods(BindingFlags.Instance | BindingFlags.Public)
            .Where(method => string.Equals(method.Name, methodName, StringComparison.OrdinalIgnoreCase)
                             && method.GetParameters().Length == arguments.Count)
            .ToList();
        if (candidates.Count == 0)
        {
            throw new DomainException($"SpEL Bean[{beanName}]不存在方法[{methodName}/{arguments.Count} 个参数]");
        }

        foreach (var candidate in candidates)
        {
            if (!TryConvert(arguments, candidate.GetParameters(), out var values))
            {
                continue;
            }
            try
            {
                return candidate.Invoke(bean, values);
            }
            catch (TargetInvocationException ex) when (ex.InnerException is not null)
            {
                throw new DomainException(ex.InnerException.Message);
            }
            catch (Exception ex)
            {
                throw new DomainException($"SpEL Bean[{beanName}.{methodName}]调用失败：{ex.Message}");
            }
        }

        throw new DomainException($"SpEL Bean[{beanName}.{methodName}]参数类型不匹配");
    }

    private static bool TryConvert(IReadOnlyList<object?> arguments, ParameterInfo[] parameters,
        out object?[] values)
    {
        values = new object?[parameters.Length];
        for (var index = 0; index < parameters.Length; index++)
        {
            if (!TryConvert(arguments[index], parameters[index].ParameterType, out values[index]))
            {
                return false;
            }
        }
        return true;
    }

    private static bool TryConvert(object? value, Type target, out object? result)
    {
        result = null;
        if (value is null)
        {
            return !target.IsValueType || Nullable.GetUnderlyingType(target) is not null;
        }

        var underlying = Nullable.GetUnderlyingType(target) ?? target;
        if (underlying == typeof(object) || underlying.IsInstanceOfType(value))
        {
            result = value;
            return true;
        }

        if (underlying.IsEnum)
        {
            return value is string enumText
                   && Enum.TryParse(underlying, enumText, true, out result);
        }

        if (value is string text)
        {
            if (underlying == typeof(Guid) && Guid.TryParse(text, out var guid))
            {
                result = guid;
                return true;
            }
            if (underlying == typeof(DateTime)
                && DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
            {
                result = time;
                return true;
            }
        }

        try
        {
            // 数值/布尔/字符串互转：decimal 5 → long/int，字符串 "5" → decimal 等
            result = Convert.ChangeType(value, underlying, CultureInfo.InvariantCulture);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
