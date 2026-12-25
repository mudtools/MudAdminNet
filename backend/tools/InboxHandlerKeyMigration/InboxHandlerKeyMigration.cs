using System.Reflection;
using System.Text.RegularExpressions;

using FreeSql;

using Mediator;

using MudAdmin.Modules.AiKnowledge.Events;
using MudAdmin.Modules.Demo.Notifications;
using MudAdmin.Modules.DocumentLibrary.EventHandlers;
using MudAdmin.Modules.Workflow.Application.Integration;
using MudAdmin.Platform.Notifications;
using MudAdmin.Persistence.FreeSql.Persistence.Inbox;
using MudAdmin.SharedKernel.Attributes;

namespace MudAdmin.Tools;

/// <summary>
/// 收件箱历史行稳定键迁移（docs/adr/0009-1.0-additional-advance-plan.md P8）：
/// 把历史类型全名（FullName）形态的 handler_name 一次性改写为 [InboxHandler] 稳定键；
/// 已是稳定键的行跳过，可重复执行；仅改 handler_name 一列。
/// 同一消息若已存在目标键记录（新旧两种形态并存），旧行按重复记录删除而非改写，避免复合主键冲突。
/// </summary>
public static partial class InboxHandlerKeyMigration
{
    /// <summary>执行迁移；返回 0 成功、1 存在无法映射的历史键（未做任何写操作）。</summary>
    public static async Task<int> RunAsync(IFreeSql fsql, bool dryRun = false, TextWriter? output = null)
    {
        output ??= Console.Out;
        // 复合主键 (message_id, handler_name) 无自增 Id，逐行按二元组改写
        var mapping = BuildFullNameMap();
        var rows = await fsql.Select<EventInboxEntry>().ToListAsync(CancellationToken.None);

        var stablePairs = rows
            .Where(row => IsStableKey(row.HandlerName))
            .Select(row => (row.MessageId, HandlerName: row.HandlerName!))
            .ToHashSet();
        var stableCount = stablePairs.Count;

        var unmapped = new SortedSet<string>(StringComparer.Ordinal);
        var toUpdate = new List<(long MessageId, string OldName, string Key)>();
        var toMergeDelete = new List<(long MessageId, string OldName)>();

        foreach (var row in rows)
        {
            var raw = row.HandlerName ?? string.Empty;
            if (IsStableKey(raw))
            {
                continue;
            }

            var fullName = NormalizeTypeToken(raw);
            if (!mapping.TryGetValue(fullName, out var key))
            {
                unmapped.Add(raw);
                continue;
            }

            if (stablePairs.Contains((row.MessageId, key)))
            {
                toMergeDelete.Add((row.MessageId, raw));
            }
            else
            {
                toUpdate.Add((row.MessageId, raw, key));
            }
        }

        await output.WriteLineAsync(
            $"扫描收件箱行：{rows.Count}，已是稳定键：{stableCount}，待迁移：{toUpdate.Count}，重复合并删除：{toMergeDelete.Count}");
        foreach (var group in toUpdate.GroupBy(item => item.Key, StringComparer.Ordinal))
        {
            await output.WriteLineAsync($"  {group.Count()} 行 → {group.Key}");
        }

        if (unmapped.Count > 0)
        {
            await output.WriteLineAsync("存在无法映射的历史处理器键（请确认处理器已标注 [InboxHandler] 且程序集已随工具引用）：");
            foreach (var token in unmapped.Take(20))
            {
                await output.WriteLineAsync($"  - {token}");
            }

            return 1;
        }

        if (dryRun)
        {
            await output.WriteLineAsync("预演模式：未修改任何数据。");
            return 0;
        }

        foreach (var (messageId, oldName, key) in toUpdate)
        {
            await fsql.Update<EventInboxEntry>()
                .Set(row => row.HandlerName, key)
                .Where(row => row.MessageId == messageId && row.HandlerName == oldName)
                .ExecuteAffrowsAsync(CancellationToken.None);
        }

        foreach (var (messageId, oldName) in toMergeDelete)
        {
            await fsql.Delete<EventInboxEntry>()
                .Where(row => row.MessageId == messageId && row.HandlerName == oldName)
                .ExecuteAffrowsAsync(CancellationToken.None);
        }

        await output.WriteLineAsync("迁移完成：收件箱处理器键已全部改写为稳定逻辑键。");
        return 0;
    }

    /// <summary>稳定键格式：{Scope}.{HandlerName}.v{SchemaVersion}</summary>
    [GeneratedRegex(@"^.+\..+\.v\d+$")]
    private static partial Regex StableKeyPattern();

    public static bool IsStableKey(string value) => StableKeyPattern().IsMatch(value);

    /// <summary>历史值可能是带程序集限定信息的形态，取逗号前的类型全限定名部分</summary>
    public static string NormalizeTypeToken(string raw)
    {
        var comma = raw.IndexOf(',');
        return (comma >= 0 ? raw[..comma] : raw).Trim();
    }

    /// <summary>
    /// FullName → 稳定键。与生产 <see cref="InboxHandlerKeys"/> 使用同一特性来源；
    /// 旁路（[SkipInbox]）处理器历史上不会写入收件箱，不参与映射。
    /// </summary>
    public static IReadOnlyDictionary<string, string> BuildFullNameMap()
    {
        var assemblies = new[]
        {
            typeof(MudAdmin.Platform.Notifications.LoginInfoNotificationHandler).Assembly,
            typeof(TestDemoValueChangedNotificationHandler).Assembly,
            typeof(AiKnowledgeIndexRequestHandler).Assembly,
            typeof(DocumentPurgedNotificationHandler).Assembly,
            typeof(WorkflowTriggerEventObserver).Assembly
        };

        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var assembly in assemblies.DistinctBy(static item => item.GetName().Name))
        {
            foreach (var type in assembly.GetTypes())
            {
                if (type is not { IsClass: true, IsAbstract: false }
                    || !type.GetInterfaces().Any(static interfaceType => interfaceType.IsGenericType
                                                               && interfaceType.GetGenericTypeDefinition()
                                                               == typeof(INotificationHandler<>)))
                {
                    continue;
                }

                if (InboxHandlerKeys.IsSkipped(type))
                {
                    continue;
                }

                var attribute = type.GetCustomAttribute<InboxHandlerAttribute>(inherit: false);
                if (attribute is null)
                {
                    continue;
                }

                map[type.FullName!] = attribute.Key;
            }
        }

        return map;
    }
}
