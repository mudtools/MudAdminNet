using System.Reflection;
using System.Text.Json;

using Mediator;

using MudAdmin.Api.Contracts.Commands;

namespace MudAdmin.ArchTests;

/// <summary>
/// 命令事务画像门禁（docs/adr/0008-1.0-pilot-validation-plan.md §P2 终态）：
/// 1) <c>CommandTransactionInventory.json</c> 覆盖全部 <see cref="ICommand{T}"/> 消息；
/// 2) <see cref="INonTransactionalCommand"/> 实现集合与清单非 Transactional 条目精确相等，分类与原因齐备；
/// 3) <c>PerItemTransaction</c> 只允许已登记的逐项独立事务编排命令；
/// 4) 旧 <c>ITransactionalCommand</c> 类型不得残留。
/// </summary>
public class CommandTransactionInventoryTests
{
    /// <summary>逐项独立事务（部分成功语义）白名单：新增须先评审并同步本清单与库存 JSON。</summary>
    private static readonly string[] PerItemTransactionWhitelist =
    [
        "MudAdmin.Modules.AiKnowledge.Application.Commands.BatchReprocessAiKnowledgeDocumentsCommand",
        "MudAdmin.Modules.AiKnowledge.Application.Commands.BatchRemoveAiKnowledgeDocumentsCommand",
        "MudAdmin.Modules.AiKnowledge.Application.Commands.RebuildAllAiKnowledgeIndexesCommand",
        "MudAdmin.Modules.AiKnowledge.Application.Commands.CrossKnowledgeBatchReprocessCommand",
        "MudAdmin.Modules.AiKnowledge.Application.Commands.CrossKnowledgeBatchRemoveCommand",
        "MudAdmin.Modules.Workflow.Application.Integration.ScanWorkflowTriggersCommand",
        "MudAdmin.Modules.Workflow.Application.Runtime.ScanEventTimersCommand",
        "MudAdmin.Modules.Workflow.Application.Runtime.BatchApproveFlowTasksCommand"
    ];

    private static readonly Assembly[] Assemblies =
    [
        typeof(MudAdmin.Api.Contracts.Dtos.Auth.LoginVo).Assembly,
        typeof(MudAdmin.Application.ApplicationExtensions).Assembly,
        typeof(MudAdmin.Install.InstallExtensions).Assembly,
        typeof(MudAdmin.Seeding.InstallSeedCatalog).Assembly,
        typeof(MudAdmin.Domain.System.SysUser).Assembly,
        typeof(MudAdmin.SharedKernel.Domain.R<>).Assembly,
        typeof(MudAdmin.Api.Controllers.Auth.AuthController).Assembly,
        Assembly.Load("MudAdmin.JobWorker"),
        Assembly.Load("MudAdmin.AIWorker"),
        .. DependencyTests.ModuleAssemblies
    ];

    private static List<Type> CommandTypes()
        => Assemblies
            .GroupBy(assembly => assembly.GetName().Name)
            .Select(group => group.First())
            .SelectMany(assembly =>
            {
                try
                {
                    return assembly.GetTypes();
                }
                catch (ReflectionTypeLoadException ex)
                {
                    return ex.Types.Where(type => type is not null).Select(type => type!);
                }
            })
            .Where(type => type.IsClass && !type.IsAbstract)
            .Where(type => type.GetInterfaces().Any(candidate =>
                candidate.IsGenericType && candidate.GetGenericTypeDefinition() == typeof(ICommand<>)))
            .ToList();

    private static List<JsonElement> InventoryCommands()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "CommandTransactionInventory.json");
        // 测试进程内多次调用：不释放 JsonDocument，元素始终可读（每次解析独立，无共享状态）
        var document = JsonDocument.Parse(File.ReadAllText(path));
        return document.RootElement.GetProperty("Commands").EnumerateArray().ToList();
    }

    [Fact]
    public void 清单应覆盖全部命令消息()
    {
        var actual = CommandTypes().Select(type => type.FullName).Order(StringComparer.Ordinal).ToList();
        var inventoried = InventoryCommands()
            .Select(entry => entry.GetProperty("Command").GetString())
            .Order(StringComparer.Ordinal)
            .ToList();

        var missing = actual.Except(inventoried, StringComparer.Ordinal).ToList();
        var extra = inventoried.Except(actual, StringComparer.Ordinal).ToList();

        Assert.True(missing.Count == 0, $"清单缺少命令：{string.Join(", ", missing)}");
        Assert.True(extra.Count == 0, $"清单多出命令：{string.Join(", ", extra)}");
    }

    [Fact]
    public void 非事务白名单应与清单精确相等且原因齐备()
    {
        var marked = CommandTypes()
            .Where(type => typeof(INonTransactionalCommand).IsAssignableFrom(type))
            .Select(type => type.FullName)
            .ToHashSet(StringComparer.Ordinal);

        var entries = InventoryCommands().Where(entry =>
            entry.GetProperty("Category").GetString() is not "Transactional").ToList();
        var inventoried = entries
            .Select(entry => entry.GetProperty("Command").GetString())
            .ToHashSet(StringComparer.Ordinal);

        var missing = marked.Except(inventoried, StringComparer.Ordinal).ToList();
        var extra = inventoried.Except(marked, StringComparer.Ordinal).ToList();
        Assert.True(missing.Count == 0, $"清单缺少非事务命令：{string.Join(", ", missing)}");
        Assert.True(extra.Count == 0, $"清单多出的命令并未实现 INonTransactionalCommand：{string.Join(", ", extra)}");

        var allowedCategories = new[] { "PureMemory", "ExternalIo", "PerItemTransaction" };
        foreach (var entry in entries)
        {
            var category = entry.GetProperty("Category").GetString();
            Assert.Contains(category, allowedCategories);
            Assert.False(string.IsNullOrWhiteSpace(entry.GetProperty("Reason").GetString()));
        }

        // Transactional 条目不得混入白名单分类，避免绕过默认事务
        var transactionalMislabeled = InventoryCommands()
            .Where(entry => entry.GetProperty("Category").GetString() is not ("Transactional" or "PureMemory" or "ExternalIo" or "PerItemTransaction"))
            .Select(entry => entry.GetProperty("Command").GetString())
            .ToList();
        Assert.True(transactionalMislabeled.Count == 0,
            $"未知分类：{string.Join(", ", transactionalMislabeled)}");
    }

    [Fact]
    public void 逐项独立事务仅允许已登记的编排命令()
    {
        var perItem = InventoryCommands()
            .Where(entry => entry.GetProperty("Category").GetString() is "PerItemTransaction")
            .Select(entry => entry.GetProperty("Command").GetString()!)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToList();
        var expected = PerItemTransactionWhitelist.OrderBy(name => name, StringComparer.Ordinal).ToList();

        Assert.Equal(expected, perItem);
    }

    [Fact]
    public void 旧事务标记类型不得残留()
    {
        var leftovers = Assemblies
            .GroupBy(assembly => assembly.GetName().Name)
            .Select(group => group.First())
            .SelectMany(assembly =>
            {
                try
                {
                    return assembly.GetTypes();
                }
                catch (ReflectionTypeLoadException ex)
                {
                    return ex.Types.Where(type => type is not null).Select(type => type!);
                }
            })
            .Where(type => type.Name == "ITransactionalCommand")
            .Select(type => type.AssemblyQualifiedName)
            .ToList();

        Assert.True(leftovers.Count == 0, $"旧事务标记接口仍存在：{string.Join(", ", leftovers)}");
    }
}
