using System.Reflection;
using System.Text.Json.Nodes;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;

using MudAdmin.SharedKernel.Web;

namespace MudAdmin.ContractTests;

/// <summary>
/// 权限点目录与基线（对应源端 @SaCheckPermission 197 处，里程碑 M2 WP2.5）：
/// 从控制器元数据自动导出「动作 → 权限码」清单，落盘为基线后任何新增/改名都会触发 diff 供人工审查，
/// 同时校验每个动作要么显式匿名、要么至少声明一个权限码（与 ArchTests 的静态门禁互补，
/// 本清单是给 Java 源端逐项比对的机器可读产物）。
/// </summary>
public sealed class PermissionCatalogTests
{
    private const string BaselineFile = "permissions.baseline.json";

    /// <summary>无权限码但允许匿名（对应源端 @Anonymous）</summary>
    private const string AnonymousMarker = "<anonymous>";

    /// <summary>无权限码但要求登录（源端仅 @SaCheckLogin / 控制器级鉴权）</summary>
    private const string AuthenticatedMarker = "<authenticated>";

    /// <summary>参与扫描的程序集：宿主 + 业务模块（新增模块时在此追加）</summary>
    private static readonly Assembly[] Assemblies =
    [
        typeof(Program).Assembly,
        typeof(MudAdmin.Modules.Demo.DemoModule).Assembly,
        typeof(MudAdmin.Modules.Workflow.WorkflowModule).Assembly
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
    public void 每个控制器动作必须显式匿名或声明权限()
    {
        var violations = new List<string>();
        foreach (var (action, codes) in BuildCatalog())
        {
            if (codes.Length == 0 || codes.Contains(string.Empty))
            {
                violations.Add(action + "：既未标 [RequirePermission]，也未标 [AllowAnonymous]/[Authorize]");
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
