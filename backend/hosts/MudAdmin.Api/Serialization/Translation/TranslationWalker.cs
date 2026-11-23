using System.Collections;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;

using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Translation;
using MudAdmin.SharedKernel.Attributes;

namespace MudAdmin.Api.Serialization.Translation;

/// <summary>
/// [Translation] 字段批量回填器（对应源 TranslationJsonFieldProcessor 的 collect → prepare → process 三阶段）：
/// 第一遍遍历响应对象图，按 (类型键, other) 分组去重收集原始值与待写回目标；
/// 第二遍对每组只调用一次批量翻译，再按"原始值 → 译文"写回字段，避免逐字段 N+1 查询。
/// 遍历范围：R&lt;T&gt;/PageResult&lt;T&gt;/集合/字典 + 产品程序集（MudAdmin.*）内的嵌套 DTO，
/// 按运行时类型判断（声明为 object 的容器也能下钻），同层引用去重防环，深度上限 8。
/// 容错：单组翻译失败只记录日志并保留原值，不影响响应写出。
/// </summary>
public static partial class TranslationWalker
{
    private const int MaxDepth = 8;

    private static readonly ConcurrentDictionary<Type, TagBinding[]> Bindings = new();

    /// <summary>每类型的“可下钻属性”数组（避免逐实例 GetProperties 反射）</summary>
    private static readonly ConcurrentDictionary<Type, PropertyInfo[]> Descendables = new();

    /// <summary>已告警过的属性读取失败（键 = 类型全名.属性名，跨请求只提示一次）</summary>
    private static readonly ConcurrentDictionary<string, byte> WarnedReadFailures = new(StringComparer.Ordinal);

    /// <summary>测试专用：类型是否已建立下钻元数据</summary>
    internal static bool HasDescendableMetadata(Type type) => Descendables.ContainsKey(type);

    /// <summary>测试专用：取（并缓存）类型的下钻属性数组</summary>
    internal static PropertyInfo[] DescendablePropertiesFor(Type type)
        => Descendables.GetOrAdd(type, static t => BuildDescendables(t));

    /// <summary>递归回填对象图中的翻译字段</summary>
    /// <param name="value">响应对象（R&lt;T&gt;/PageResult&lt;T&gt;/集合/自定义 DTO）</param>
    /// <param name="service">翻译服务</param>
    /// <param name="logger">日志（翻译失败时记录，可为 null）</param>
    /// <param name="ct">取消令牌</param>
    public static Task ApplyAsync(object? value, ITranslationService service, ILogger? logger, CancellationToken ct)
        => ApplyCoreAsync(value, () => service, logger, ct);

    /// <summary>
    /// 递归回填对象图中的翻译字段（翻译服务延迟解析）。翻译服务依赖数据库，
    /// 响应中没有 [Translation] 字段时不解析，首次安装向导等无数据库场景的接口因此不受影响。
    /// </summary>
    public static Task ApplyAsync(object? value, Func<ITranslationService> serviceFactory, ILogger? logger,
        CancellationToken ct)
        => ApplyCoreAsync(value, serviceFactory, logger, ct);

    private static async Task ApplyCoreAsync(object? value, Func<ITranslationService> serviceFactory, ILogger? logger,
        CancellationToken ct)
    {
        var context = new CollectContext();
        Collect(value, context, 0, logger);
        if (context.Assignments.Count == 0)
        {
            return;
        }

        var service = serviceFactory();
        foreach (var group in context.Assignments.GroupBy(a => (a.Binding.Attribute.TypeKey, a.Binding.Attribute.Other)))
        {
            string[] sources = [.. group.Select(a => a.Source).Distinct(StringComparer.Ordinal)];
            IReadOnlyDictionary<string, string?>? translated = null;
            var started = Stopwatch.GetTimestamp();
            var outcome = "ok";
            try
            {
                translated = await service.TranslateBatchAsync(group.Key.TypeKey, sources, group.Key.Other, ct);
            }
            catch (OperationCanceledException)
            {
                TranslationMetrics.Record(group.Key.TypeKey, "canceled", Stopwatch.GetElapsedTime(started));
                throw;
            }
            catch (Exception ex)
            {
                outcome = "error";
                if (logger is not null)
                {
                    LogBatchFailed(logger, group.Key.TypeKey, ex);
                }
            }

            TranslationMetrics.Record(group.Key.TypeKey, outcome, Stopwatch.GetElapsedTime(started));

            if (translated is null)
            {
                continue;
            }

            foreach (var assignment in group)
            {
                if (!translated.TryGetValue(assignment.Source, out var text) || string.IsNullOrEmpty(text))
                {
                    continue;
                }

                try
                {
                    assignment.Binding.Tag.SetValue(assignment.Target, text);
                }
                catch (Exception ex)
                {
                    if (logger is not null)
                    {
                        LogAssignFailed(logger, assignment.Binding.Tag.Name, ex);
                    }
                }
            }
        }
    }

    /// <summary>第一遍：收集待翻译字段与待写回目标</summary>
    private static void Collect(object? value, CollectContext context, int depth, ILogger? logger)
    {
        if (value is null || depth > MaxDepth)
        {
            return;
        }

        var type = value.GetType();
        if (IsScalar(type))
        {
            return;
        }

        // 字典只遍历 value（对应源 JsonValueEnhancer 的 Map 分支）
        if (value is IDictionary dictionary)
        {
            if (!context.Visited.Add(value))
            {
                return;
            }
            try
            {
                foreach (DictionaryEntry entry in dictionary)
                {
                    Collect(entry.Value, context, depth + 1, logger);
                }
            }
            finally
            {
                context.Visited.Remove(value);
            }
            return;
        }

        if (value is IEnumerable enumerable)
        {
            if (!context.Visited.Add(value))
            {
                return;
            }
            try
            {
                foreach (var item in enumerable)
                {
                    Collect(item, context, depth + 1, logger);
                }
            }
            finally
            {
                context.Visited.Remove(value);
            }
            return;
        }

        if (!ShouldDescend(type))
        {
            return;
        }

        if (!context.Visited.Add(value))
        {
            return;
        }

        try
        {
            foreach (var binding in Bindings.GetOrAdd(type, static t => Bind(t)))
            {
                string? source;
                try
                {
                    // 统一 InvariantCulture：源值多为 long/string，但 decimal 等类型不得受请求文化影响
                    source = Convert.ToString(binding.Mapper.GetValue(value), CultureInfo.InvariantCulture);
                }
                catch (Exception ex)
                {
                    WarnReadFailureOnce(logger, type, binding.Mapper, ex);
                    continue;
                }

                if (!string.IsNullOrEmpty(source))
                {
                    context.Assignments.Add(new Assignment(value, binding, source));
                }
            }

            foreach (var property in DescendablePropertiesFor(type))
            {
                object? child;
                try
                {
                    child = property.GetValue(value);
                }
                catch (Exception ex)
                {
                    WarnReadFailureOnce(logger, type, property, ex);
                    continue;
                }
                Collect(child, context, depth + 1, logger);
            }
        }
        finally
        {
            context.Visited.Remove(value);
        }
    }

    /// <summary>构建并缓存“可下钻属性”数组（非标量、非索引器、可读）</summary>
    private static PropertyInfo[] BuildDescendables(Type type)
    {
        var properties = new List<PropertyInfo>();
        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!property.CanRead || property.GetIndexParameters().Length > 0 || IsScalar(property.PropertyType))
            {
                continue;
            }
            properties.Add(property);
        }
        return [.. properties];
    }

    /// <summary>属性 getter 异常只告警一次并跳过，避免单个坏属性放大为整个响应 500</summary>
    private static void WarnReadFailureOnce(ILogger? logger, Type type, PropertyInfo property, Exception exception)
    {
        if (logger is null)
        {
            return;
        }

        var key = (type.FullName ?? type.Name) + "." + property.Name;
        if (WarnedReadFailures.TryAdd(key, 0))
        {
            LogPropertyReadFailed(logger, key, exception);
        }
    }

    /// <summary>标量/框架基础类型不进入遍历</summary>
    private static bool IsScalar(Type type)
        => type.IsPrimitive || type.IsEnum || type == typeof(string) || type == typeof(decimal)
           || type == typeof(DateTime) || type == typeof(DateTimeOffset) || type == typeof(TimeSpan)
           || type == typeof(Guid) || type == typeof(DateOnly) || type == typeof(TimeOnly)
           || type == typeof(byte[]);

    /// <summary>只下钻产品程序集内的类型，避免遍历框架对象图</summary>
    private static bool ShouldDescend(Type type)
    {
        var assembly = type.Assembly.GetName().Name;
        return assembly is not null && assembly.StartsWith("MudAdmin.", StringComparison.Ordinal);
    }

    /// <summary>收集类型的 [Translation] 绑定（Tag 属性 ← mapper 属性）</summary>
    private static TagBinding[] Bind(Type type)
    {
        var bindings = new List<TagBinding>();
        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            var attribute = property.GetCustomAttributes(typeof(TranslationAttribute), true)
                .OfType<TranslationAttribute>()
                .FirstOrDefault();
            if (attribute is null || !property.CanWrite)
            {
                continue;
            }

            // mapper 缺省推导：属性名去 Tag 后缀（输出字段约定为"来源字段名 + Tag"）
            var mapperName = string.IsNullOrEmpty(attribute.Mapper)
                ? (property.Name.EndsWith("Tag", StringComparison.Ordinal) ? property.Name[..^3] : property.Name)
                : attribute.Mapper;
            var mapper = type.GetProperty(mapperName,
                BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
            if (mapper is null || mapper == property)
            {
                continue;
            }

            bindings.Add(new TagBinding(property, attribute, mapper));
        }
        return [.. bindings];
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "翻译类型 {TypeKey} 批量回填失败，字段保留原值")]
    private static partial void LogBatchFailed(ILogger logger, string typeKey, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "翻译字段 {Property} 写回失败，字段保留原值")]
    private static partial void LogAssignFailed(ILogger logger, string property, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "翻译遍历读取属性 {Property} 失败，已跳过该属性")]
    private static partial void LogPropertyReadFailed(ILogger logger, string property, Exception exception);

    private sealed record TagBinding(PropertyInfo Tag, TranslationAttribute Attribute, PropertyInfo Mapper);

    private sealed record Assignment(object Target, TagBinding Binding, string Source);

    private sealed class CollectContext
    {
        /// <summary>当前遍历路径上的引用（防环；同一实例在兄弟节点重复出现时允许再次收集）</summary>
        public HashSet<object> Visited { get; } = new(ReferenceEqualityComparer.Instance);

        public List<Assignment> Assignments { get; } = [];
    }
}
