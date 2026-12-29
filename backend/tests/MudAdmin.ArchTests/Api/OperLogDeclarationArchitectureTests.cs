using System.Reflection;

using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;

using MudAdmin.Modules.AiKnowledge;
using MudAdmin.SharedKernel.Log;
using MudAdmin.SharedKernel.Web;

namespace MudAdmin.ArchTests;

/// <summary>
/// 操作日志声明门禁（docs/需求说明-01-系统基础设施.md）：
/// <b>所有</b>写操作 Action（POST/PUT/PATCH/DELETE）都必须动作级声明，且显式给出 BusinessType 与 Action，
/// 禁止依赖按 HTTP 方法/路由推断的兜底路径。
/// 不要求控制器带类级 [OperLog]——只标类级而不标动作会让细粒度语义回落到「新增/修改/删除」；
/// 完全未标注的控制器则连日志都不会产生，两种情况都必须被本门禁拦下。
/// 业务查询 GET 同样必须动作级声明（类级标注只覆盖写操作，不会让查询落库）。
/// GET 写操作（如账户解锁）按查询门禁校验，业务类型仍由动作级显式给出。
/// </summary>
public class OperLogDeclarationArchitectureTests
{
    private static readonly string[] WriteMethods = ["POST", "PUT", "PATCH", "DELETE"];
    private static readonly string[] QueryMethods = ["GET", "HEAD"];

    /// <summary>
    /// 显式豁免清单（键 = 控制器.动作，理由必须写清楚）。
    /// 豁免只用于"确实不应进入操作日志"的端点；新增豁免需同步在方案文档中说明。
    /// </summary>
    private static readonly IReadOnlyDictionary<string, string> Exemptions =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            // 认证入口：登录成功/失败已由 sys_login_info 独立留痕；登录、刷新、注册、社交回调多为匿名请求，
            // 写操作日志既无操作人上下文，也会与登录日志重复。
            ["AuthController.Login"] = "登录日志独立留痕，且为匿名入口",
            ["AuthController.Logout"] = "登录日志独立留痕，且 token 可能已失效",
            ["AuthController.Refresh"] = "令牌刷新无业务副作用，登录日志已覆盖会话变更",
            ["AuthController.Register"] = "注册为匿名入口，用户上下文尚不存在",
            ["AuthController.SocialCallback"] = "社交登录回调，登录日志独立留痕",
            ["AuthController.EntryConfig"] = "入口配置为匿名只读探测，无操作人上下文",
            // AI 助手：会话内容属于用户隐私（可能含业务数据），且流式响应无法作为常规响应体采集；
            // 模型配置的运维审计由 AiModelController 承担。
            ["AiChatController.Chat"] = "聊天内容属用户隐私，不写入操作日志",
            ["AiChatController.ChatStream"] = "流式响应无法采集，且内容属用户隐私",
            ["AiChatController.SavePreference"] = "个人 AI 偏好，非管理审计对象",
            // 会话的删除/回滚已迁移到 AiSessionController 并显式写操作日志（会话与轮次被物理清理）。
            // 安装向导：仅首次安装可用，此时数据库/用户上下文尚未建立，日志无处落库；
            // 安装过程证据由安装报告（/install/report）单独留存。
            ["InstallController.VerifyToken"] = "安装期无数据库/用户上下文，证据由安装报告留存",
            ["InstallController.TestDatabase"] = "安装期连通性探测，无业务副作用",
            ["InstallController.TestRedis"] = "安装期连通性探测，无业务副作用",
            ["InstallController.TestVectorStore"] = "安装期向量存储连通性探测，无业务副作用",
            ["InstallController.Execute"] = "安装期无数据库/用户上下文，证据由安装报告留存",
            // 文档分享解析/内容读取为匿名入口，访问审计由 document_access_log 独立留存；
            // 操作日志需要登录用户上下文，且分享码/提取码不得进入运维日志。
            ["DocumentPublicShareController.Resolve"] = "匿名分享解析，访问审计由文档访问日志留存",
            ["DocumentPublicShareController.Content"] = "匿名分享内容读取，访问审计由文档访问日志留存",
            // 树形批量导入的「解析预览」是高频只读探测：每次粘贴/选文件都会触发，
            // 记录会淹没业务审计；确认导入（Import）仍逐次留痕。
            ["SysDeptController.Parse"] = "导入解析预览为高频只读探测，不记审计流",
            ["SysDeptController.ParseText"] = "导入解析预览为高频只读探测，不记审计流",
            ["DocumentController.Parse"] = "导入解析预览为高频只读探测，不记审计流",
            ["DocumentController.ParseText"] = "导入解析预览为高频只读探测，不记审计流",
        };

    /// <summary>
    /// 查询豁免清单（键 = 控制器.动作，理由必须写清楚）：
    /// 仅用于基础设施/匿名高频端点，业务查询必须显式声明并落库。
    /// </summary>
    private static readonly IReadOnlyDictionary<string, string> QueryExemptions =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            // 安装向导：安装期数据库/用户上下文尚未建立，状态/预检/报告/日志均为本机运维轮询。
            ["InstallController.Status"] = "安装期轮询，无业务审计价值",
            ["InstallController.Precheck"] = "安装期环境预检，无业务审计价值",
            ["InstallController.Report"] = "安装报告证据单独留存，且安装期无用户上下文",
            ["InstallController.Logs"] = "安装日志证据单独留存，且安装期无用户上下文",
            // 登录页高频/匿名端点：逐个记录会淹没业务审计，且无操作人上下文。
            ["CaptchaController.GetCode"] = "登录页图形验证码，高频匿名请求",
            ["ResourceCodeController.SmsCode"] = "短信验证码，高频匿名请求",
            ["ResourceCodeController.EmailCode"] = "邮件验证码，高频匿名请求",
            // SSE 长连接：建连/断开不是查询语义，且连接期间可能持续数分钟到数小时。
            ["SseController.Connect"] = "SSE 长连接建连，非查询语义",
            // 树形批量导入模板下载/底稿导出是准备阶段的工具型下载，不改变任何业务状态；
            // 真正需要留痕的确认导入（Import）仍按写操作逐次记录。
            ["SysDeptController.ImportTemplate"] = "导入模板下载为工具型下载，不记审计流",
            ["SysDeptController.TreeTemplate"] = "部门树底稿导出为工具型下载，不记审计流",
            ["DocumentController.ImportTemplate"] = "导入模板下载为工具型下载，不记审计流",
            ["DocumentController.TreeTemplate"] = "分类树底稿导出为工具型下载，不记审计流",
        };

    [Theory]
    [InlineData("EntryTicket")]
    [InlineData("EntryExchange")]
    public void 入口票据审计不得采集票据或令牌(string action)
    {
        var method = typeof(MudAdmin.Api.Controllers.Auth.AuthController).GetMethod(action)!;
        var attribute = method.GetCustomAttributes<OperLogAttribute>(true).Single();

        Assert.False(attribute.IsSaveRequestData);
        Assert.False(attribute.IsSaveResponseData);
    }

    [Theory]
    [InlineData("RegisterPushToken")]
    [InlineData("RemovePushToken")]
    public void 设备推送令牌审计不得采集请求或响应(string action)
    {
        var method = typeof(MudAdmin.Api.Controllers.Monitor.SysUserOnlineController).GetMethod(action)!;
        var attribute = method.GetCustomAttributes<OperLogAttribute>(true).Single();

        Assert.False(attribute.IsSaveRequestData);
        Assert.False(attribute.IsSaveResponseData);
    }

    [Fact]
    public void 写操作接口必须显式声明业务类型与动作()
    {
        var violations = new List<string>();

        foreach (var controller in EnumerateControllers())
        {
            foreach (var method in EnumerateWriteActions(controller))
            {
                if (Exemptions.ContainsKey(KeyOf(controller, method)))
                {
                    continue;
                }

                var attribute = method.GetCustomAttributes<OperLogAttribute>(true).FirstOrDefault();
                if (attribute is null)
                {
                    violations.Add($"{controller.Name}.{method.Name}: 缺少动作级 [OperLog]（不会落库或回落到方法推断）");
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

    [Fact]
    public void 查询接口必须动作级声明业务类型与动作()
    {
        var violations = new List<string>();

        foreach (var controller in EnumerateControllers())
        {
            foreach (var method in EnumerateQueryActions(controller))
            {
                if (QueryExemptions.ContainsKey(KeyOf(controller, method)))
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
                    violations.Add($"{controller.Name}.{method.Name}: 未声明 Action（列表无法展示「做了什么」）");
                }

                // 查询一律归 Query：Other 会把查询与「连通性测试/票据签发」等杂项混在一起，
                // 前端类型列与筛选失去区分能力（历史缺陷：所有查询都落 Other）。
                if (attribute.BusinessType == BusinessType.Other)
                {
                    violations.Add($"{controller.Name}.{method.Name}: 查询端点应声明 BusinessType.Query 而不是 Other");
                }
            }
        }

        Assert.True(violations.Count == 0,
            "查询操作日志声明不完整：\n" + string.Join("\n", violations));
    }

    [Fact]
    public void 查询豁免清单不得引用不存在的查询操作()
    {
        var actual = EnumerateControllers()
            .SelectMany(controller => EnumerateQueryActions(controller).Select(method => KeyOf(controller, method)))
            .ToHashSet(StringComparer.Ordinal);

        var stale = QueryExemptions.Keys.Where(key => !actual.Contains(key)).ToArray();
        Assert.True(stale.Length == 0,
            "查询日志豁免清单已失效（对应端点不存在或已不是查询操作），请清理：\n" + string.Join("\n", stale));
    }

    [Fact]
    public void 豁免清单不得引用不存在的写操作()
    {
        var actual = EnumerateControllers()
            .SelectMany(controller => EnumerateWriteActions(controller).Select(method => KeyOf(controller, method)))
            .ToHashSet(StringComparer.Ordinal);

        var stale = Exemptions.Keys.Where(key => !actual.Contains(key)).ToArray();
        Assert.True(stale.Length == 0,
            "操作日志豁免清单已失效（对应端点不存在或其已不再是写操作），请清理：\n" + string.Join("\n", stale));
    }

    private static IEnumerable<Type> EnumerateControllers()
        => new[]
            {
                typeof(MudAdmin.Api.Controllers.System.SysUserController).Assembly,
                // 模块三拆后控制器位于 Api 程序集；扫描面沿用既有清单（AiKnowledge / DocumentLibrary）
                typeof(MudAdmin.Modules.AiKnowledge.AiKnowledgeApiModule).Assembly,
                typeof(MudAdmin.Modules.DocumentLibrary.DocumentLibraryApiModule).Assembly,
                // 智能体编排：组件/编译/运行/恢复与模板库端点（GET 查询、写动作均显式声明）
                typeof(MudAdmin.Modules.AiOrchestration.AiOrchestrationApiModule).Assembly
            }
            .SelectMany(assembly => assembly.GetTypes())
            .Where(static type => !type.IsAbstract && typeof(ControllerBase).IsAssignableFrom(type));

    private static IEnumerable<MethodInfo> EnumerateWriteActions(Type controller)
        => controller.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(static method => HasHttpMethod(method, WriteMethods));

    private static IEnumerable<MethodInfo> EnumerateQueryActions(Type controller)
        => controller.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(static method => HasHttpMethod(method, QueryMethods));

    private static bool HasHttpMethod(MethodInfo method, string[] httpMethods)
        => method.GetCustomAttributes<HttpMethodAttribute>(true)
            .SelectMany(static attribute => attribute.HttpMethods)
            .Any(httpMethod => httpMethods.Contains(httpMethod, StringComparer.OrdinalIgnoreCase));

    private static string KeyOf(Type controller, MethodInfo method) => $"{controller.Name}.{method.Name}";
}