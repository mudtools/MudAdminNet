using System.Reflection;
using System.Text.Json.Nodes;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;

using MudAdmin.SharedKernel.Web;

using MudAdmin.Modules.OrgSync;

namespace MudAdmin.ContractTests;

/// <summary>
/// 权限点目录与基线
/// 从控制器元数据自动导出「动作 → 权限码」清单，落盘为基线后任何新增/改名都会触发 diff 供人工审查，
/// 同时校验每个动作要么显式匿名、要么至少声明一个权限码（与 ArchTests 的静态门禁互补，
/// 本清单是给 Java 源端逐项比对的机器可读产物）。
/// </summary>
public sealed class PermissionCatalogTests
{
    private const string BaselineFile = "permissions.baseline.json";

    /// <summary>无权限码但允许匿名</summary>
    private const string AnonymousMarker = "<anonymous>";

    /// <summary>无权限码但要求登录（源端仅 @SaCheckLogin / 控制器级鉴权）</summary>
    private const string AuthenticatedMarker = "<authenticated>";

    /// <summary>
    /// 显式允许仅登录访问的动作白名单：登录/个人资料、公共下拉与实时通道、演示模块。
    /// 新端点默认必须声明业务权限码；只有在这里逐项登记并说明理由，才允许保持 [Authorize]。
    /// </summary>
    private static readonly HashSet<string> AuthenticatedOnlyActions = new(StringComparer.Ordinal)
    {
        // 已登录用户的社会化绑定与主动解锁。
        "AuthController.SocialCallback",
        "AuthController.Unlock",

        // 演示模块端点（不承载生产业务权限）。
        "DemoCacheController.Test1",
        "DemoCacheController.Test2",
        "DemoCacheController.Test3",
        "DemoCacheController.Test6",
        "DemoMqttController.Send",
        "DemoRateLimiterController.Test",
        "DemoRateLimiterController.TestCluster",
        "DemoRateLimiterController.TestIp",
        "DemoRateLimiterController.TestObj",
        "DemoRedisLockController.TestLock4j",
        "DemoRedisLockController.TestLock4jLockTemplate",
        "DemoSensitiveController.Test",
        "SwaggerDemoController.Upload",
        "TestDemoController.Add",
        "TestDemoController.Delete",
        "TestDemoController.Export",
        "TestDemoController.ExportPdf",
        "TestDemoController.Get",
        "TestDemoController.List",
        "TestDemoController.Update",

        // 所有登录用户均需要的全局能力。
        "AuthController.EntryTicket",
        "FlowCategoryController.CategoryTree",
        "ResourceAccessCatalogController.GetSchema",
        "SseController.Connect",
        "SysAboutController.Info",
        "SysBusinessAppController.My",
        "SysConfigController.GetConfigKey",
        "SysDictDataController.DictType",
        // 批量版字典下拉，与单类型端点同权限：登录可读公共字典数据
        "SysDictDataController.DictTypes",
        "SysDictDataController.Version",
        "SysDictTypeController.Optionselect",
        "SysMenuController.GetRouters",
        "SysMessageController.BatchMarkRead",
        "SysMessageController.GetBox",
        "SysMessageController.MarkRead",
        "SysSocialController.List",
        "SysUserController.Profile",
        "SysUserController.UpdateAvatar",
        "SysUserController.UpdateProfile",
        "SysUserController.UpdatePwd",
        "SysUserOnlineController.GetInfo",
        "SysUserOnlineController.RegisterPushToken",
        "SysUserOnlineController.RemovePushToken",
        "SysUserOnlineController.RemoveSelf",

        // AI 提案确认/取消：权限按提案业务种类分流（文档上传 / 流程发起 / 待办办理），
        // 动态判定见 RequireAiToolActionPermissionAttribute；提案归属与状态由命令层校验。
        "AiToolController.CancelAction",
        "AiToolController.ConfirmAction",

        // 流程设计器只读元数据与附件上传（具体实例/任务数据仍由应用层对象守卫保护）。
        "FlowDesignerController.HandlerDict",
        "FlowDesignerController.HandlerFeedback",
        "FlowDesignerController.HandlerResult",
        "FlowDesignerController.HandlerType",
        "FlowDesignerController.ListenerList",
        "FlowDesignerController.NodeExt",
        "WorkflowFormUploadController.Upload"
    };

    /// <summary>参与扫描的程序集：宿主 + 业务模块 Api（控制器随三拆迁入 Api 程序集）</summary>
    private static readonly Assembly[] Assemblies =
    [
        typeof(Program).Assembly,
        typeof(MudAdmin.Modules.Demo.DemoApiModule).Assembly,
        typeof(MudAdmin.Modules.DocumentLibrary.DocumentLibraryApiModule).Assembly,
        typeof(MudAdmin.Modules.Workflow.WorkflowApiModule).Assembly,
        typeof(MudAdmin.Modules.AiKnowledge.AiKnowledgeApiModule).Assembly,
        typeof(MudAdmin.Modules.OrgSync.OrgSyncApiModule).Assembly
    ];

    /// <summary>动作 → 权限码集合（键为 Controller.Action，值按字母序）</summary>
    private static SortedDictionary<string, string[]> BuildCatalog()
    {
        var catalog = new SortedDictionary<string, string[]>(StringComparer.Ordinal);

        foreach (var controller in Assemblies
                     .SelectMany(assembly => assembly.GetTypes())
                     .Where(type => type is { IsClass: true, IsAbstract: false }
                                    && type.GetCustomAttribute<ApiControllerAttribute>() is not null))
        {
            var controllerAnonymous = controller.GetCustomAttribute<AllowAnonymousAttribute>() is not null;
            var controllerAuthorized = controller.GetCustomAttributes<AuthorizeAttribute>(inherit: true).Any();
            var controllerPermissions = controller.GetCustomAttributes<RequirePermissionAttribute>();

            foreach (var action in controller.GetMethods(BindingFlags.Public | BindingFlags.Instance)
                         .Where(method => method.GetCustomAttributes<HttpMethodAttribute>().Any()))
            {
                var permissions = action.GetCustomAttributes<RequirePermissionAttribute>().ToList();
                if (permissions.Count == 0)
                {
                    permissions.AddRange(controllerPermissions);
                }

                var codes = permissions
                    .SelectMany(attribute => attribute.Permissions)
                    .Select(code => code.Trim())
                    .Where(code => code.Length > 0)
                    .Distinct(StringComparer.Ordinal)
                    .OrderBy(code => code, StringComparer.Ordinal)
                    .ToArray();

                var anonymous = controllerAnonymous
                                || action.GetCustomAttribute<AllowAnonymousAttribute>() is not null;
                var authorized = controllerAuthorized
                                 || action.GetCustomAttributes<AuthorizeAttribute>(inherit: true).Any();

                // 无权限码的动作记录访问级别标记，便于与基线比对"匿名/仅登录"的变化
                catalog[$"{controller.Name}.{action.Name}"] = codes.Length > 0
                    ? codes
                    : [anonymous ? AnonymousMarker : authorized ? AuthenticatedMarker : string.Empty];
            }
        }

        return catalog;
    }

    private static JsonObject ToJson(SortedDictionary<string, string[]> catalog)
    {
        var actions = new JsonObject();
        foreach (var (key, codes) in catalog)
        {
            actions[key] = new JsonArray([.. codes.Select(code => JsonValue.Create(code))]);
        }

        var allCodes = catalog.Values
            .SelectMany(codes => codes)
            .Where(code => !code.StartsWith('<'))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(code => code, StringComparer.Ordinal)
            .ToArray();

        return new JsonObject
        {
            ["actions"] = actions,
            ["codes"] = new JsonArray([.. allCodes.Select(code => JsonValue.Create(code))])
        };
    }

    [Fact]
    public void 每个控制器动作必须显式匿名仅登录白名单或声明权限()
    {
        var violations = new List<string>();
        foreach (var (action, codes) in BuildCatalog())
        {
            if (codes.Length == 0 || codes.Contains(string.Empty))
            {
                violations.Add(action + "：既未标 [RequirePermission]，也未标 [AllowAnonymous]/[Authorize]");
                continue;
            }

            if (codes.Contains(AuthenticatedMarker) && !AuthenticatedOnlyActions.Contains(action))
            {
                violations.Add(action + "：仅登录端点未登记到 AuthenticatedOnlyActions 白名单，请补充业务权限码");
                continue;
            }

            var malformed = codes
                .Where(code => !code.StartsWith('<'))
                .Where(code => code.Contains(' ') || !code.Contains(':'))
                .ToList();
            if (malformed.Count > 0)
            {
                violations.Add(action + "：权限码格式异常 " + string.Join(",", malformed));
            }
        }

        Assert.True(violations.Count == 0,
            "权限点声明不完整（对应源端 @SaCheckPermission）：\n  " + string.Join("\n  ", violations));
    }

    [Fact]
    public void 仅登录白名单不得包含已不存在或已升级权限的端点()
    {
        var catalog = BuildCatalog();
        var stale = AuthenticatedOnlyActions
            .Where(action => !catalog.TryGetValue(action, out var codes) || !codes.Contains(AuthenticatedMarker))
            .OrderBy(action => action, StringComparer.Ordinal)
            .ToList();

        Assert.True(stale.Count == 0,
            "仅登录白名单存在失效条目，请同步清理：\n  " + string.Join("\n  ", stale));
    }

    /// <summary>
    /// 权限目录基线：默认要求精确一致（新增/删除/改名都需走 MUDADMIN_CONTRACT_UPDATE=1 重生成并审查），
    /// 避免权限码在重构中被静默改名导致线上越权或拒绝服务。
    /// </summary>
    [Fact]
    public void 权限目录应与基线一致()
    {
        var catalog = BuildCatalog();
        var current = ToJson(catalog);

        if (OpenApiSurface.UpdateMode)
        {
            OpenApiSurface.WriteBaseline(BaselineFile, current);
            return;
        }

        var baseline = OpenApiSurface.TryReadBaseline(BaselineFile);
        if (baseline is null)
        {
            OpenApiSurface.WriteBaseline(BaselineFile, current);
            Assert.Fail($"权限基线缺失，已生成 Baselines/{BaselineFile}；请审查后提交，再执行门禁。");
        }

        var currentText = OpenApiSurface.Serialize(current);
        var baselineText = OpenApiSurface.Serialize(baseline);
        Assert.True(string.Equals(currentText, baselineText, StringComparison.Ordinal),
            $"权限点目录与基线不一致（动作 {catalog.Count} 个、权限码 "
            + $"{current["codes"]!.AsArray().Count} 个）。确认变更后执行 "
            + "MUDADMIN_CONTRACT_UPDATE=1 dotnet test tests/MudAdmin.ContractTests 重生成并审查 diff。");
    }
}
