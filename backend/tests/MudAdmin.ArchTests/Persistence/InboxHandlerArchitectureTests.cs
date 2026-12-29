using System.Reflection;
using System.Text.RegularExpressions;

using Mediator;

using MudAdmin.Modules.AiKnowledge.Events;
using MudAdmin.Modules.Demo.Notifications;
using MudAdmin.Modules.DocumentLibrary.EventHandlers;
using MudAdmin.Modules.Workflow.Application.Integration;
using MudAdmin.Platform.Notifications;
using MudAdmin.SharedKernel.Attributes;

namespace MudAdmin.ArchTests;

/// <summary>
/// Inbox 稳定 Handler 键门禁（docs/adr/0009-1.0-additional-advance-plan.md P8）：
/// 1) 全部生产通知处理器必须标注 [InboxHandler]（参与去重）或 [SkipInbox]（旁路），二者互斥；
/// 2) 稳定键全局唯一且格式为 {Scope}.{HandlerName}.v{SchemaVersion}，生产键值与登记清单精确相等；
/// 3) [SkipInbox] 集合精确相等（只允许 Platform 三个纯日志/策略处理器）。
/// </summary>
public sealed class InboxHandlerArchitectureTests
{
    /// <summary>生产键值登记清单：新增处理器必须同步本清单，改动既有键视为破坏历史行归一。</summary>
    private static readonly Dictionary<string, string> ExpectedKeys = new(StringComparer.Ordinal)
    {
        ["MudAdmin.Modules.AiKnowledge.Events.AiKnowledgeIndexRequestHandler"] = "AiKnowledge.IndexRequest.v1",
        ["MudAdmin.Modules.AiKnowledge.Events.AiKnowledgeOcrProofreadRequestHandler"] = "AiKnowledge.OcrProofreadRequest.v1",
        ["MudAdmin.Modules.AiKnowledge.Events.DocumentImportToKnowledgeRequestedHandler"] = "AiKnowledge.DocumentImportRequest.v1",
        ["MudAdmin.Modules.Demo.Notifications.TestDemoValueChangedNotificationHandler"] = "Demo.ValueChanged.v1",
        ["MudAdmin.Modules.DocumentLibrary.EventHandlers.DocumentPurgedNotificationHandler"] = "DocumentLibrary.DocumentPurged.v1",
        ["MudAdmin.Modules.Workflow.Application.Integration.WorkflowTriggerEventObserver"] = "Workflow.DomainEventObserved.v1"
    };

    private static readonly HashSet<string> ExpectedSkipped = new(StringComparer.Ordinal)
    {
        "MudAdmin.Platform.Notifications.LoginInfoNotificationHandler",
        "MudAdmin.Platform.Notifications.OperLogNotificationHandler",
        "MudAdmin.Platform.Notifications.SysClientPolicyChangedNotificationHandler"
    };

    private static readonly Regex KeyPattern = new(@"^.+\..+\.v\d+$", RegexOptions.Compiled);

    [Fact]
    public void 全部生产通知处理器必须标注稳定键或显式旁路()
    {
        var handlers = ProductionHandlers().ToList();
        Assert.NotEmpty(handlers);

        // 金丝雀：典型处理器必须被扫描命中，避免枚举失效导致空转
        Assert.Contains(handlers, type => type == typeof(DocumentPurgedNotificationHandler));
        Assert.Contains(handlers, type => type == typeof(WorkflowTriggerEventObserver));

        var offenders = handlers
            .Select(type => (Type: type, Inbox: type.GetCustomAttribute<InboxHandlerAttribute>(inherit: false) is not null,
                Skipped: type.GetCustomAttribute<SkipInboxAttribute>(inherit: false) is not null))
            .Where(item => item.Inbox == item.Skipped) // 必须恰好其一：都没标或两者都标都不合法
            .Select(item => $"{item.Type.FullName}（[InboxHandler]={item.Inbox}, [SkipInbox]={item.Skipped}）")
            .ToList();

        Assert.True(offenders.Count == 0,
            "通知处理器必须恰好标注 [InboxHandler] 或 [SkipInbox] 之一（二者互斥）：\n  " + string.Join("\n  ", offenders));
    }

    [Fact]
    public void 稳定键应全局唯一且与登记清单精确相等()
    {
        var actual = ProductionHandlers()
            .Select(type => (Type: type.FullName!, Key: type.GetCustomAttribute<InboxHandlerAttribute>(inherit: false)?.Key))
            .Where(item => item.Key is not null)
            .ToList();

        Assert.Equal(ExpectedKeys.Count, actual.Count);

        var mismatched = actual.Where(item => !ExpectedKeys.TryGetValue(item.Type, out var key) || key != item.Key)
            .Select(item => $"{item.Type} → {item.Key}")
            .ToList();
        Assert.True(mismatched.Count == 0,
            "处理器稳定键与登记清单不一致（新增/改名须同步 ExpectedKeys）：\n  " + string.Join("\n  ", mismatched));

        var malformed = actual.Where(item => !KeyPattern.IsMatch(item.Key!)).Select(item => item.Key).ToList();
        Assert.True(malformed.Count == 0,
            "稳定键必须形如 {Scope}.{HandlerName}.v{SchemaVersion}：\n  " + string.Join("\n  ", malformed));

        var duplicates = FindDuplicateKeys(actual.Select(item => item.Key!));
        Assert.True(duplicates.Count == 0, "稳定键重复：\n  " + string.Join("\n  ", duplicates));
    }

    [Fact]
    public void SkipInbox集合应精确等于Platform三处理器()
    {
        var skipped = ProductionHandlers()
            .Where(type => type.GetCustomAttribute<SkipInboxAttribute>(inherit: false) is not null)
            .Select(type => type.FullName!)
            .ToHashSet(StringComparer.Ordinal);

        var unexpected = skipped.Except(ExpectedSkipped, StringComparer.Ordinal).ToList();
        var missing = ExpectedSkipped.Except(skipped, StringComparer.Ordinal).ToList();
        Assert.True(unexpected.Count == 0 && missing.Count == 0,
            "SkipInbox 集合漂移（应为 Platform 三个纯日志/策略处理器）："
            + (unexpected.Count > 0 ? "\n  多余：" + string.Join("; ", unexpected) : string.Empty)
            + (missing.Count > 0 ? "\n  缺失：" + string.Join("; ", missing) : string.Empty));
    }

    [Fact]
    public void 负向夹具_漏标注_重复键_格式错误均应命中判据()
    {
        var duplicateKeys = FindDuplicateKeys(["Demo.ValueChanged.v1", "Demo.ValueChanged.v1"]);
        Assert.Contains("Demo.ValueChanged.v1", duplicateKeys);

        var uniqueKeys = FindDuplicateKeys(["Demo.ValueChanged.v1", "Demo.Other.v1"]);
        Assert.Empty(uniqueKeys);

        // 漏标注判据：未标注且未旁路的类型必须出现在违规清单（与 Fact 1 同一谓词）
        var offender = new[] { typeof(UnannotatedMarker), typeof(AnnotatedMarker) }
            .Select(type => (Type: type, Inbox: type.GetCustomAttribute<InboxHandlerAttribute>(inherit: false) is not null,
                Skipped: type.GetCustomAttribute<SkipInboxAttribute>(inherit: false) is not null))
            .Where(item => item.Inbox == item.Skipped)
            .Select(item => item.Type)
            .ToList();
        Assert.Contains(typeof(UnannotatedMarker), offender);
        Assert.DoesNotContain(typeof(AnnotatedMarker), offender);
    }

    /// <summary>重复键判定（供正反向用例共用；保持与 Fact 2 相同的口径）。</summary>
    private static List<string> FindDuplicateKeys(IEnumerable<string> keys)
        => keys.GroupBy(key => key, StringComparer.Ordinal)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key)
            .ToList();

    /// <summary>生产程序集内全部具体通知处理器（排除测试程序集与编译器生成类型）。</summary>
    private static IEnumerable<Type> ProductionHandlers()
    {
        var assemblies = new[]
        {
            typeof(MudAdmin.Platform.Serialization.Translation.TranslationService).Assembly,
            typeof(MudAdmin.Install.InstallExtensions).Assembly,
            typeof(MudAdmin.Persistence.FreeSql.Persistence.FreeSqlConfigurator).Assembly,
            typeof(MudAdmin.Application.ApplicationExtensions).Assembly,
            typeof(MudAdmin.Api.Controllers.Auth.AuthController).Assembly
        }.Concat(DependencyTests.ModuleAssemblies)
            .DistinctBy(static assembly => assembly.GetName().Name);

        foreach (var assembly in assemblies)
        {
            Type[] types;
            try
            {
                types = assembly.GetTypes();
            }
            catch (ReflectionTypeLoadException ex)
            {
                types = ex.Types.Where(static type => type is not null).Cast<Type>().ToArray();
            }

            foreach (var type in types)
            {
                if (type is not { IsClass: true, IsAbstract: false }
                    || type.GetCustomAttribute<System.Runtime.CompilerServices.CompilerGeneratedAttribute>() is not null)
                {
                    continue;
                }

                if (!type.GetInterfaces().Any(static interfaceType => interfaceType.IsGenericType
                                                                && interfaceType.GetGenericTypeDefinition()
                                                                == typeof(INotificationHandler<>)))
                {
                    continue;
                }

                yield return type;
            }
        }
    }

    [InboxHandler("Tests.Negative.Annotated.v1")]
    private sealed class AnnotatedMarker;

    private sealed class UnannotatedMarker;
}
