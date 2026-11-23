using System.Reflection;

using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;

using RuoYi.SharedKernel.Web;

namespace RuoYi.ArchTests;

/// <summary>
/// 操作日志声明门禁（operlog-remediation-plan A12）：
/// 带 [OperLog] 的控制器，其写操作 Action（POST/PUT/PATCH/DELETE）必须动作级声明，
/// 且必须显式给出 BusinessType 与 Action，禁止回落到按 HTTP 方法推断的兜底路径。
/// GET 写操作（如账户解锁）不在本门禁范围，但仍可显式标注。
/// </summary>
public class OperLogDeclarationArchitectureTests
{
    private static readonly string[] WriteMethods = ["POST", "PUT", "PATCH", "DELETE"];

    [Fact]
    public void 写操作接口必须显式声明业务类型与动作()
    {
        var assembly = typeof(RuoYi.Api.Controllers.System.SysUserController).Assembly;
        var violations = new List<string>();

        foreach (var controller in assembly.GetTypes()
                     .Where(static type => !type.IsAbstract && typeof(ControllerBase).IsAssignableFrom(type)))
        {
            var actions = controller
                .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Where(static method => method.GetCustomAttributes<HttpMethodAttribute>(true).Any())
                .ToArray();

            var hasOperLog = controller.GetCustomAttributes<OperLogAttribute>(true).Any()
                             || actions.Any(static method =>
                                 method.GetCustomAttributes<OperLogAttribute>(true).Any());
            if (!hasOperLog)
            {
                continue;
            }

            foreach (var method in actions)
            {
                var isWrite = method.GetCustomAttributes<HttpMethodAttribute>(true)
                    .SelectMany(static attribute => attribute.HttpMethods)
                    .Any(static httpMethod => WriteMethods.Contains(httpMethod, StringComparer.OrdinalIgnoreCase));
                if (!isWrite)
                {
                    continue;
                }

                var attribute = method.GetCustomAttributes<OperLogAttribute>(true).FirstOrDefault();
                if (attribute is null)
                {
                    violations.Add($"{controller.Name}.{method.Name}: 缺少动作级 [OperLog]（会回落到方法推断）");
                    continue;
                }

                if (attribute.BusinessType is null)
                {
                    violations.Add($"{controller.Name}.{method.Name}: 未显式声明 BusinessType");
                }

                if (string.IsNullOrWhiteSpace(attribute.Action))
                {
                    violations.Add($"{controller.Name}.{method.Name}: 未声明 Action（列表无法展示「做了什么」）");
                }
            }
        }

        Assert.True(violations.Count == 0,
            "写操作操作日志声明不完整：\n" + string.Join("\n", violations));
    }
}
