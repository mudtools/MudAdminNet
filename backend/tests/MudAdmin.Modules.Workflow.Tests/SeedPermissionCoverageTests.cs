using MudAdmin.Infrastructure.Install;
using System.Reflection;

using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;

using MudAdmin.Infrastructure.Abstractions.Install;
using MudAdmin.SharedKernel.Web;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>
/// 权限码与安装种子一致性门禁（W-10 / W-09 的回归护栏）：
/// 控制器声明的每个 <c>workflow:*</c> 权限码都必须出现在安装种子（核心 + 已启用模块贡献者）的菜单/按钮里，
/// 否则线上除超管外没有任何角色能被授予该权限 —— 端点存在但永远 403。
///
/// 该门禁此前缺失时曾漏掉「FlowEventWaitController 声明 workflow:eventWait:* 但种子无对应按钮」。
/// 工作流菜单已迁到 <c>WorkflowInstallSeedContributor</c> 声明，故断言口径必须聚合模块贡献者，
/// 只看 <see cref="InstallSeedData"/> 会漏掉消息投递、定时扫描、事件等待、全部待办等码。
/// </summary>
public sealed class SeedPermissionCoverageTests
{
    [Fact]
    public void 工作流控制器声明的权限码必须在安装种子中存在()
    {
        var seeded = SeededMenuPerms();
        var declared = DeclaredPermissionCodes();

        var missing = declared.Where(code => !seeded.Contains(code)).OrderBy(code => code, StringComparer.Ordinal).ToArray();

        Assert.True(missing.Length == 0,
            "以下权限码已在控制器声明，但安装种子（菜单/按钮）中没有对应行，普通角色无法被授予：\n  "
            + string.Join("\n  ", missing));
    }

    [Fact]
    public void 安装种子中的按钮权限码必须至少被一个控制器使用()
    {
        var declared = DeclaredPermissionCodes().ToHashSet(StringComparer.Ordinal);

        // 只校验工作流的 F（按钮）行：
        // - 其他模块的按钮归属各自模块的控制器，本测试项目不引用它们；
        // - C（菜单）行的 perms 允许承载「列表」类只读码，其消费点见各 List 端点。
        var orphan = SeededMenus()
            .Where(menu => menu.Type == "F" && !string.IsNullOrWhiteSpace(menu.Perms))
            .Select(menu => menu.Perms!)
            .Where(code => code.StartsWith("workflow:", StringComparison.Ordinal))
            .Where(code => !declared.Contains(code))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(code => code, StringComparer.Ordinal)
            .ToArray();

        Assert.True(orphan.Length == 0,
            "以下按钮权限码在种子里存在，但没有任何控制器端点使用（前端 v-access 会永远失效）：\n  "
            + string.Join("\n  ", orphan));
    }

    /// <summary>核心 + 本程序集内已启用模块贡献者声明的全部菜单。</summary>
    private static IReadOnlyList<MenuSeed> SeededMenus()
    {
        var moduleAssemblies = new[] { typeof(WorkflowModule).Assembly };
        var bundles = InstallSeedCatalog.BuildBundles(
            InstallSeedCatalog.LoadContributors(moduleAssemblies), moduleAssemblies);
        return bundles.SelectMany(bundle => bundle.Data.Menus).ToList();
    }

    private static HashSet<string> SeededMenuPerms() => SeededMenus()
        .Select(menu => menu.Perms)
        .Where(perms => !string.IsNullOrWhiteSpace(perms))
        .Select(perms => perms!)
        .ToHashSet(StringComparer.Ordinal);

    /// <summary>扫描工作流模块控制器上声明的全部权限码（方法级优先，回落到类级）</summary>
    private static IReadOnlyCollection<string> DeclaredPermissionCodes()
    {
        var assembly = typeof(WorkflowModule).Assembly;
        return assembly.GetTypes()
            .Where(type => type is { IsClass: true, IsAbstract: false })
            .Where(type => type.GetCustomAttribute<ApiControllerAttribute>() is not null)
            .SelectMany(controller =>
            {
                var controllerPermissions = controller.GetCustomAttributes<RequirePermissionAttribute>();
                return controller
                    .GetMethods(BindingFlags.Public | BindingFlags.Instance)
                    .Where(method => method.GetCustomAttributes<HttpMethodAttribute>().Any())
                    .Select(method =>
                    {
                        var own = method.GetCustomAttributes<RequirePermissionAttribute>().ToList();
                        return own.Count > 0 ? own : controllerPermissions.ToList();
                    })
                    .SelectMany(attributes => attributes)
                    .SelectMany(attribute => attribute.Permissions)
                    .Select(code => code.Trim());
            })
            .Where(code => code.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
    }
}
