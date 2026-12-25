using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;

using MudAdmin.SharedKernel.Attributes;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.ArchTests;

/// <summary>
/// 发件箱稳定事件键门禁（docs/adr/0008-1.0-pilot-validation-plan.md P1）：
/// 1) 每个生产领域事件必须标注 <see cref="EventTypeAttribute"/>（未标注则落库/反序列化失败）；
/// 2) 稳定键全局唯一且符合 {Context}.{EventName}.v{SchemaVersion} 格式；
/// 3) 已发布事件集合的规范键齐全（新增事件漏标即在此拦截）；
/// 4) 发件箱实现不得再出现程序集限定名/旧别名等过渡语义。
/// </summary>
public sealed class DomainEventTypeArchitectureTests
{
    /// <summary>生产领域事件所在程序集：核心域 + 运行时发现的模块程序集（测试程序集不参与）</summary>
    private static readonly Assembly[] ProductionAssemblies =
    [
        typeof(MudAdmin.Domain.System.SysUser).Assembly,
        .. DependencyTests.ModuleAssemblies
    ];

    [Fact]
    public void 生产领域事件必须标注稳定键()
    {
        var missing = ProductionAssemblies
            .DistinctBy(assembly => assembly.GetName().Name)
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => type is { IsClass: true, IsAbstract: false }
                           && typeof(IDomainEvent).IsAssignableFrom(type))
            .Where(type => type.GetCustomAttribute<EventTypeAttribute>(inherit: false) is null)
            .Select(type => type.FullName!)
            .ToList();

        Assert.True(missing.Count == 0,
            "以下领域事件未标注 [EventType(\"{Context}.{EventName}.v{SchemaVersion}\")]，发件箱将无法解析稳定键：\n  "
            + string.Join("\n  ", missing));
    }

    [Fact]
    public void 稳定键应全局唯一且格式合法()
    {
        var registrations = ProductionAssemblies
            .DistinctBy(assembly => assembly.GetName().Name)
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => type is { IsClass: true, IsAbstract: false }
                           && typeof(IDomainEvent).IsAssignableFrom(type))
            .Select(type => (Type: type, Attribute: type.GetCustomAttribute<EventTypeAttribute>(inherit: false)))
            .Where(item => item.Attribute is not null)
            .ToList();
        Assert.NotEmpty(registrations);

        var duplicates = registrations
            .GroupBy(item => item.Attribute!.Key, StringComparer.Ordinal)
            .Where(group => group.Count() > 1)
            .Select(group => $"{group.Key} ← {string.Join(", ", group.Select(item => item.Type.FullName))}")
            .ToList();
        Assert.True(duplicates.Count == 0, "稳定键重复会导致反序列化歧义：\n  " + string.Join("\n  ", duplicates));

        var malformed = registrations
            .Where(IsMalformed)
            .Select(item => $"{item.Type.FullName}: {item.Attribute!.Key}")
            .ToList();
        Assert.True(malformed.Count == 0,
            "稳定键必须形如 {Context}.{EventName}.v{SchemaVersion}（版本 >= 1，且末段与 SchemaVersion 一致）：\n  "
            + string.Join("\n  ", malformed));
    }

    private static bool IsMalformed((Type Type, EventTypeAttribute? Attribute) item)
    {
        var attribute = item.Attribute!;
        if (!Regex.IsMatch(attribute.Key, @"^.+\..+\.v\d+$") || attribute.SchemaVersion < 1)
        {
            return true;
        }

        var text = attribute.Key[(attribute.Key.LastIndexOf('.') + 2)..];
        return !int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed)
               || parsed != attribute.SchemaVersion;
    }

    [Fact]
    public void 已发布领域事件的规范键应齐全()
    {
        var keys = ProductionAssemblies
            .DistinctBy(assembly => assembly.GetName().Name)
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => type is { IsClass: true, IsAbstract: false }
                           && typeof(IDomainEvent).IsAssignableFrom(type))
            .Select(type => type.GetCustomAttribute<EventTypeAttribute>(inherit: false)?.Key)
            .Where(key => key is not null)
            .ToHashSet(StringComparer.Ordinal);

        var expected = new[]
        {
            "Platform.SysClientPolicyChanged.v1",
            "Demo.TestDemoValueChanged.v1",
            "AiKnowledge.IndexRequested.v1",
            "AiKnowledge.OcrProofreadRequested.v1",
            "Documents.DocumentPurged.v1"
        };
        var absent = expected.Where(key => !keys.Contains(key)).ToList();

        Assert.True(absent.Count == 0,
            "缺少预期稳定键（事件改名/漏标时此金丝雀必须同步更新，不允许静默丢失）：\n  "
            + string.Join("\n  ", absent));
    }

    [Fact]
    public void 发件箱实现不得残留程序集限定名或别名语义()
    {
        var offenders = ArchScan.Snapshots(Path.Combine(ArchScan.BackendRoot, "framework", "MudAdmin.Persistence.FreeSql"))
            .Where(snapshot => snapshot.Path.Contains(
                $"{Path.DirectorySeparatorChar}Outbox{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .SelectMany(snapshot => snapshot.Lines.Select((line, index) => (snapshot.Path, LineNumber: index + 1, Line: line)))
            .Where(item => item.Line.Contains("AssemblyQualifiedName", StringComparison.Ordinal)
                           || item.Line.Contains("LegacyEventTypeAlias", StringComparison.Ordinal)
                           || item.Line.Contains(", Version=", StringComparison.Ordinal))
            .Select(item => $"{item.Path}:{item.LineNumber}")
            .ToList();

        Assert.True(offenders.Count == 0,
            "发件箱只能按稳定逻辑键落库/反序列化，不得回退到程序集限定名或历史别名：\n  "
            + string.Join("\n  ", offenders));
    }
}
