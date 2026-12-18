using MudAdmin.Infrastructure.Abstractions.Translation;
using System.Reflection;
using System.Runtime.CompilerServices;

using MudAdmin.Api.Contracts.Translation;
using MudAdmin.Api.Serialization;
using MudAdmin.Platform.Serialization.Translation.Providers;
using MudAdmin.SharedKernel.Attributes;

namespace MudAdmin.ArchTests;

/// <summary>
/// 翻译标注门禁（docs/需求说明-01-系统基础设施.md）：
/// [Translation] 的配置错误在运行期全部表现为“字段永远为空”，必须在构建期拦住。
/// 校验四项：字典类型必填、Mapper 可解析且可读、目标属性可写、类型键必须有对应翻译实现。
/// 说明：Provider 的 TypeKey 均为常量表达式，故用未初始化实例读取（不触发构造依赖）。
/// </summary>
public sealed class TranslationArchitectureTests
{
    /// <summary>参与扫描的程序集（模块经 MudAdmin.Api 的传递引用进入）</summary>
    private static readonly Assembly[] ScannedAssemblies = Deduplicate(
        typeof(TranslationResultFilter).Assembly,
        typeof(MudAdmin.Api.Contracts.Dtos.Auth.LoginVo).Assembly,
        typeof(MudAdmin.Domain.System.SysUser).Assembly,
        typeof(MudAdmin.Platform.Serialization.Translation.TranslationService).Assembly,
        typeof(MudAdmin.Install.InstallExtensions).Assembly,
        typeof(MudAdmin.Seeding.InstallSeedCatalog).Assembly,
        MudAdmin.Modules.Demo.DemoModule.Assembly,
        MudAdmin.Modules.Workflow.WorkflowModule.Assembly);

    private static Assembly[] Deduplicate(params Assembly[] assemblies)
        => assemblies.DistinctBy(assembly => assembly.GetName().Name).ToArray();

    /// <summary>所有翻译实现（模块经传递引用进入扫描范围）</summary>
    private static IEnumerable<Type> ProviderTypes()
        => ScannedAssemblies.SelectMany(assembly => assembly.GetTypes())
            .Where(type => !type.IsAbstract && typeof(ITranslationProvider).IsAssignableFrom(type));

    /// <summary>所有带 [Translation] 的输出属性（与遍历器一致：只处理公共实例属性）</summary>
    private static IEnumerable<(Type Type, PropertyInfo Property, TranslationAttribute Attribute)> Translations()
        => ScannedAssemblies
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => type is { IsClass: true, IsAbstract: false })
            .SelectMany(type => type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Select(property => (Type: type, Property: property, Attribute:
                    property.GetCustomAttribute<TranslationAttribute>(inherit: true)))
                .Where(item => item.Attribute is not null)
                .Select(item => (item.Type, item.Property, item.Attribute!)));

    [Fact]
    public void 字典标签必须声明字典类型()
    {
        var violations = Translations()
            .Where(item => item.Attribute.TypeKey == TranslationTypes.DictTypeToLabel)
            .Where(item => string.IsNullOrWhiteSpace(item.Attribute.DictType))
            .Select(item => $"{item.Type.FullName}.{item.Property.Name}")
            .ToList();

        Assert.True(violations.Count == 0,
            "以下 [Translation(DICT_LABEL)] 缺少 DictType，字典标签将永远为空：" + string.Join("、", violations));
    }

    [Fact]
    public void 翻译来源字段必须可解析且可读()
    {
        var violations = new List<string>();
        foreach (var (type, property, attribute) in Translations())
        {
            var mapper = ResolveMapper(type, property, attribute);
            if (mapper is null)
            {
                violations.Add($"{type.FullName}.{property.Name}（找不到来源属性 {MapperName(property, attribute)}）");
            }
            else if (!mapper.CanRead)
            {
                violations.Add($"{type.FullName}.{property.Name}（来源属性 {mapper.Name} 不可读）");
            }
        }

        Assert.True(violations.Count == 0,
            "以下 [Translation] 的来源字段无法解析：" + string.Join("、", violations));
    }

    [Fact]
    public void 翻译目标属性必须可写且不同于来源字段()
    {
        var violations = new List<string>();
        foreach (var (type, property, attribute) in Translations())
        {
            if (!property.CanWrite)
            {
                violations.Add($"{type.FullName}.{property.Name}（目标属性不可写）");
                continue;
            }

            var mapper = ResolveMapper(type, property, attribute);
            if (mapper == property)
            {
                violations.Add($"{type.FullName}.{property.Name}（来源字段与目标字段相同）");
            }
        }

        Assert.True(violations.Count == 0,
            "以下 [Translation] 的目标属性不合法：" + string.Join("、", violations));
    }

    [Fact]
    public void 翻译类型键必须有实现()
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        var failures = new List<string>();
        foreach (var type in ProviderTypes())
        {
            try
            {
                var provider = (ITranslationProvider)RuntimeHelpers.GetUninitializedObject(type);
                keys.Add(provider.TypeKey);
            }
            catch (Exception ex)
            {
                failures.Add($"{type.FullName}（{ex.GetType().Name}：{ex.Message}）");
            }
        }

        // 内置四类必须先有实现，避免“门禁自身失效”时静默通过
        Assert.Contains(TranslationTypes.DictTypeToLabel, keys);
        Assert.Contains(TranslationTypes.UserIdToName, keys);
        Assert.Contains(TranslationTypes.UserIdToNickname, keys);
        Assert.Contains(TranslationTypes.DeptIdToName, keys);
        Assert.Contains(TranslationTypes.OssIdToUrl, keys);
        Assert.True(failures.Count == 0,
            "以下翻译实现的 TypeKey 必须是常量表达式（不得依赖实例字段）：" + string.Join("、", failures));

        var violations = Translations()
            .Where(item => !keys.Contains(item.Attribute.TypeKey))
            .Select(item => $"{item.Type.FullName}.{item.Property.Name} → {item.Attribute.TypeKey}")
            .ToList();

        Assert.True(violations.Count == 0,
            "以下 [Translation] 的类型键没有对应实现（字段将永远为空）：" + string.Join("、", violations));
    }

    /// <summary>
    /// 批量默认实现是逐条回落（N+1），只适合“无法一次取数”的极少数实现。
    /// 任何 Provider 只写单值方法都会静默退化为逐条查询，故在此强制显式重写批量。
    /// </summary>
    [Fact]
    public void 翻译实现必须重写批量方法()
    {
        var violations = ProviderTypes()
            .Where(type => type.GetMethod(nameof(ITranslationProvider.TranslateBatchAsync),
                [typeof(IReadOnlyCollection<string>), typeof(string), typeof(CancellationToken)])?.DeclaringType
                == typeof(TranslationProviderBase))
            .Select(type => type.FullName!)
            .ToList();

        Assert.True(violations.Count == 0,
            "以下翻译实现未重写 TranslateBatchAsync，会退化为逐条查询：" + string.Join("、", violations));
    }

    /// <summary>与 TranslationWalker 相同的缺省推导：显式 Mapper 或“属性名去 Tag 后缀”</summary>
    private static PropertyInfo? ResolveMapper(Type type, PropertyInfo property, TranslationAttribute attribute)
        => type.GetProperty(MapperName(property, attribute),
            BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);

    private static string MapperName(PropertyInfo property, TranslationAttribute attribute)
        => string.IsNullOrEmpty(attribute.Mapper)
            ? (property.Name.EndsWith("Tag", StringComparison.Ordinal) ? property.Name[..^3] : property.Name)
            : attribute.Mapper;
}
