using System.Reflection;

using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;

using MudAdmin.Modules.Workflow.Controllers;
using MudAdmin.SharedKernel.Log;
using MudAdmin.SharedKernel.Web;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>
/// 工作流模块查询日志声明门禁：模块扩展不在 ArchTests 的 Api 程序集扫描范围内，
/// 在模块测试内保证所有业务 GET 动作级声明（operlog 查询日志补齐）。
/// </summary>
public class OperLogQueryDeclarationTests
{
    private static readonly string[] QueryMethods = ["GET", "HEAD"];

    [Theory]
    [InlineData(nameof(FlowDesignerController.SaveJson))]
    [InlineData(nameof(FlowDesignerController.ExecuteHandle))]
    public void 设计器写接口必须动作级声明业务类型与动作(string actionName)
    {
        var method = typeof(FlowDesignerController).GetMethod(actionName)!;
        var attribute = method.GetCustomAttributes<OperLogAttribute>(true).FirstOrDefault();

        Assert.NotNull(attribute);
        Assert.Equal(BusinessType.Update, attribute.BusinessType);
        Assert.False(string.IsNullOrWhiteSpace(attribute.Action));
    }

    [Fact]
    public void 工作流查询接口必须动作级声明()
    {
        var assembly = typeof(WorkflowModule).Assembly;
        var violations = new List<string>();

        foreach (var controller in assembly.GetTypes()
                     .Where(static type => !type.IsAbstract && typeof(ControllerBase).IsAssignableFrom(type)))
        {
            foreach (var method in controller.GetMethods(BindingFlags.Public | BindingFlags.Instance
                                                          | BindingFlags.DeclaredOnly))
            {
                var isQuery = method.GetCustomAttributes<HttpMethodAttribute>(true)
                    .SelectMany(static attribute => attribute.HttpMethods)
                    .Any(httpMethod => QueryMethods.Contains(httpMethod, StringComparer.OrdinalIgnoreCase));
                if (!isQuery)
                {
                    continue;
                }

                var attribute = method.GetCustomAttributes<OperLogAttribute>(true).FirstOrDefault();
                if (attribute is null)
                {
                    violations.Add($"{controller.Name}.{method.Name}: 缺少动作级 [OperLog]（查询请求不会落库）");
                    continue;
                }

                if (attribute.BusinessType is null)
                {
                    violations.Add($"{controller.Name}.{method.Name}: 未显式声明 BusinessType");
                }

                if (string.IsNullOrWhiteSpace(attribute.Action))
                {
                    violations.Add($"{controller.Name}.{method.Name}: 未声明 Action");
                }

                if (attribute.BusinessType == BusinessType.Other)
                {
                    violations.Add($"{controller.Name}.{method.Name}: 查询端点应声明 BusinessType.Query 而不是 Other");
                }
            }
        }

        Assert.True(violations.Count == 0,
            "工作流查询操作日志声明不完整：\n" + string.Join("\n", violations));
    }
}
