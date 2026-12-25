using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;

using FreeSql;

using MudAdmin.Modules.AiKnowledge.Events;
using MudAdmin.Modules.Demo.Domain;
using MudAdmin.Modules.DocumentLibrary.Events;
using MudAdmin.Persistence.FreeSql.Persistence.Outbox;
using MudAdmin.SharedKernel.Attributes;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Tools;

/// <summary>
/// 发件箱历史行键迁移（docs/adr/0008-1.0-pilot-validation-plan.md P1）：
/// 把历史程序集限定名（AQN）形态的 event_type 一次性改写为稳定逻辑键并补写 schema_version；
/// 已是稳定键的行跳过，可重复执行；仅改 event_type / schema_version 两列。
/// </summary>
public static partial class OutboxEventKeyMigration
{
    /// <summary>执行迁移；返回 0 成功、1 存在无法映射的历史键（未做任何写操作）。</summary>
    public static async Task<int> RunAsync(IFreeSql fsql, bool dryRun = false, int batchSize = 200,
        TextWriter? output = null)
    {
        output ??= Console.Out;
        var mapping = BuildFullNameMap();
        var rows = await fsql.Select<DomainEventOutboxEntry>().ToListAsync(CancellationToken.None);

        var unmapped = new SortedSet<string>(StringComparer.Ordinal);
        var toMigrate = new Dictionary<string, List<long>>(StringComparer.Ordinal);
        var stableCount = 0;

        foreach (var row in rows)
        {
            var raw = row.EventType ?? string.Empty;
            if (IsStableKey(raw))
            {
                stableCount++;
                continue;
            }

            var fullName = NormalizeTypeToken(raw);
            if (!mapping.TryGetValue(fullName, out var key))
            {
                unmapped.Add(raw);
                continue;
            }

            if (!toMigrate.TryGetValue(key, out var ids))
            {
                ids = [];
                toMigrate[key] = ids;
            }
            ids.Add(row.Id);
        }

        await output.WriteLineAsync(
            $"扫描发件箱行：{rows.Count}，已是稳定键：{stableCount}，待迁移：{toMigrate.Values.Sum(static list => list.Count)}");
        foreach (var (key, ids) in toMigrate)
        {
            await output.WriteLineAsync($"  {ids.Count} 行 → {key}");
        }

        if (unmapped.Count > 0)
        {
            await output.WriteLineAsync("存在无法映射的历史事件类型（请确认事件类已标注 [EventType] 且程序集已随工具引用）：");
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

        foreach (var (key, ids) in toMigrate)
        {
            var version = int.Parse(key[(key.LastIndexOf('.') + 2)..], CultureInfo.InvariantCulture);
            foreach (var chunk in ids.Chunk(batchSize))
            {
                await fsql.Update<DomainEventOutboxEntry>()
                    .Set(row => row.EventType, key)
                    .Set(row => row.SchemaVersion, version)
                    .Where(row => chunk.Contains(row.Id))
                    .ExecuteAffrowsAsync(CancellationToken.None);
            }
        }

        await output.WriteLineAsync("迁移完成：发件箱事件类型已全部改写为稳定逻辑键。");
        return 0;
    }

    /// <summary>稳定键格式：{Context}.{EventName}.v{SchemaVersion}</summary>
    [GeneratedRegex(@"^.+\..+\.v\d+$")]
    private static partial Regex StableKeyPattern();

    public static bool IsStableKey(string value) => StableKeyPattern().IsMatch(value);

    /// <summary>AQN「Namespace.Type, Assembly, Version=...」取类型全限定名部分</summary>
    public static string NormalizeTypeToken(string raw)
    {
        var comma = raw.IndexOf(',');
        return (comma >= 0 ? raw[..comma] : raw).Trim();
    }

    /// <summary>FullName → 稳定键。与生产 <see cref="DomainEventTypeRegistry"/> 使用同一特性来源。</summary>
    public static IReadOnlyDictionary<string, string> BuildFullNameMap()
    {
        var assemblies = new[]
        {
            typeof(MudAdmin.Domain.System.SysUser).Assembly,
            typeof(TestDemoValueChangedEvent).Assembly,
            typeof(AiKnowledgeIndexRequestedEvent).Assembly,
            typeof(DocumentPurgedEvent).Assembly
        };

        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var assembly in assemblies.DistinctBy(static item => item.GetName().Name))
        {
            foreach (var type in assembly.GetTypes())
            {
                if (type is not { IsClass: true, IsAbstract: false } || !typeof(IDomainEvent).IsAssignableFrom(type))
                {
                    continue;
                }

                var attribute = type.GetCustomAttribute<EventTypeAttribute>(inherit: false);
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
