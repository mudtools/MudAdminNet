using System.Reflection;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using MudAdmin.SharedKernel.Web;

namespace MudAdmin.ArchTests;

/// <summary>
/// 授权架构门禁（docs/需求说明-02-组织机构权限架构.md）：
/// FallbackPolicy 默认要求认证后，[AllowAnonymous] 与权限特性不得同时出现在同一端点，
/// 否则权限检查被匿名放行静默绕过。
/// </summary>
public class AuthorizationArchitectureTests
{
    private static readonly Assembly[] ControllerAssemblies =
    [
        typeof(MudAdmin.Api.Controllers.Auth.AuthController).Assembly,
        MudAdmin.Modules.Demo.DemoApiModule.Assembly,
        MudAdmin.Modules.DocumentLibrary.DocumentLibraryApiModule.Assembly,
        MudAdmin.Modules.Workflow.WorkflowApiModule.Assembly
    ];

    [Fact]
    public void 匿名端点不得携带权限特性()
    {
        var violations = new List<string>();
        foreach (var assembly in ControllerAssemblies)
        {
            var controllers = assembly.GetTypes()
                .Where(t => t.IsClass && !t.IsAbstract && typeof(ControllerBase).IsAssignableFrom(t));
            foreach (var controller in controllers)
            {
                var typeAnonymous = controller.GetCustomAttribute<AllowAnonymousAttribute>() is not null;
                var typePerms = controller.GetCustomAttributes<RequirePermissionAttribute>()
                    .Concat<object>(controller.GetCustomAttributes<RequireRoleAttribute>()).ToList();

                foreach (var method in controller.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                {
                    var anonymous = typeAnonymous || method.GetCustomAttribute<AllowAnonymousAttribute>() is not null;
                    if (!anonymous)
                    {
                        continue;
                    }

                    var perms = typePerms
                        .Concat(method.GetCustomAttributes<RequirePermissionAttribute>())
                        .Concat<object>(method.GetCustomAttributes<RequireRoleAttribute>());
                    if (perms.Any())
                    {
                        violations.Add($"{controller.FullName}.{method.Name}");
                    }
                }
            }
        }

        Assert.True(violations.Count == 0,
            "以下匿名端点携带权限特性（权限检查将被静默绕过）：" + string.Join("、", violations));
    }
}