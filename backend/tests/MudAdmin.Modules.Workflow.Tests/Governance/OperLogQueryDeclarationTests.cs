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

    /// <summary>
    /// 查询豁免清单（键 = 控制器.动作，理由必须写清楚）。
    /// 树形批量导入的模板下载/底稿导出是准备阶段的工具型下载，不改变业务状态；
    /// 确认导入（Import）仍按写操作逐次留痕。
    /// </summary>
    private static readonly IReadOnlyDictionary<string, string> QueryExemptions =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["FlowCategoryController.ImportTemplate"] = "导入模板下载为工具型下载，不记审计流",
            ["FlowCategoryController.TreeTemplate"] = "分类树底稿导出为工具型下载，不记审计流",
        };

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

    [Theory]
    [InlineData("FlowFormController", "Startable", "GET", "workflow:task:start", BusinessType.Query, true)]
    [InlineData("FlowFormController", "StartableForm", "GET", "workflow:task:start", BusinessType.Query, true)]
    [InlineData("FlowFormController", "Start", "POST", "workflow:task:start", BusinessType.Insert, true)]
    [InlineData("FlowTaskController", "StartWorkFlow", "POST", "workflow:task:start", BusinessType.Insert, true)]
    [InlineData("FlowDefinitionController", "GetGrants", "GET", "workflow:definition:scope", BusinessType.Query, false)]
    [InlineData("FlowDefinitionController", "SaveGrants", "PUT", "workflow:definition:scope", BusinessType.Grant, false)]
    [InlineData("FlowCategoryController", "GetGrants", "GET", "workflow:definition:scope", BusinessType.Query, false)]
    [InlineData("FlowCategoryController", "SaveGrants", "PUT", "workflow:definition:scope", BusinessType.Grant, false)]
    public void 发起与范围端点必须动作级声明权限日志及访问策略(
        string controllerName, string actionName, string httpMethod, string permission,
        BusinessType businessType, bool crossClient)
    {
        var controller = typeof(WorkflowApiModule).Assembly.GetTypes()
            .Single(type => type.Name == controllerName);
        var method = controller.GetMethod(actionName)!;
        var http = method.GetCustomAttributes<HttpMethodAttribute>(true)
            .SelectMany(attribute => attribute.HttpMethods).ToArray();
        var permissionAttribute = method.GetCustomAttributes<RequirePermissionAttribute>(true).FirstOrDefault();
        var operLog = method.GetCustomAttributes<OperLogAttribute>(true).FirstOrDefault();

        Assert.Contains(httpMethod, http);
        Assert.NotNull(permissionAttribute);
        Assert.Equal([permission], permissionAttribute.Permissions);
        Assert.NotNull(operLog);
        Assert.Equal(businessType, operLog.BusinessType);
        Assert.False(string.IsNullOrWhiteSpace(operLog.Action));

        if (httpMethod is "POST" or "PUT")
        {
            Assert.NotNull(method.GetCustomAttributes<RepeatSubmitAttribute>(true).FirstOrDefault());
        }

        var access = method.GetCustomAttributes<ClientAccessAttribute>(true).FirstOrDefault()
                     ?? controller.GetCustomAttributes<ClientAccessAttribute>(true).FirstOrDefault();
        if (crossClient)
        {
            Assert.NotNull(access);
            Assert.Equal(["admin", "biz"], access.Domains.OrderBy(domain => domain));
            Assert.Equal(["app", "pc"], access.DeviceTypes.OrderBy(device => device));
        }
        else
        {
            Assert.Null(access);
        }
    }

    [Fact]
    public void 工作流查询接口必须动作级声明()
    {
        var assembly = typeof(WorkflowApiModule).Assembly;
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

                if (QueryExemptions.ContainsKey($"{controller.Name}.{method.Name}"))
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

    [Fact]
    public void 查询豁免清单不得引用不存在的查询操作()
    {
        var assembly = typeof(WorkflowApiModule).Assembly;
        var actual = assembly.GetTypes()
            .Where(static type => !type.IsAbstract && typeof(ControllerBase).IsAssignableFrom(type))
            .SelectMany(controller => controller.GetMethods(BindingFlags.Public | BindingFlags.Instance
                                                          | BindingFlags.DeclaredOnly))
            .Where(method => method.GetCustomAttributes<HttpMethodAttribute>(true)
                .SelectMany(attribute => attribute.HttpMethods)
                .Any(httpMethod => QueryMethods.Contains(httpMethod, StringComparer.OrdinalIgnoreCase)))
            .Select(method => $"{method.DeclaringType?.Name}.{method.Name}")
            .ToHashSet(StringComparer.Ordinal);

        var stale = QueryExemptions.Keys.Where(key => !actual.Contains(key)).ToArray();
        Assert.True(stale.Length == 0,
            "查询日志豁免清单已失效（对应端点不存在或已不是查询操作），请清理：\n" + string.Join("\n", stale));
    }
}
