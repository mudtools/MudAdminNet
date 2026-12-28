using Microsoft.Extensions.Options;

using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Api.Middleware;

/// <summary>
/// 未安装门禁（Development 环境豁免）：数据库连接串尚未配置时（首次部署未完成安装向导、
/// 且运维未注入连接串），除安装向导与健康探活外的一切业务请求在进入认证/限流管道前短路。
/// 否则匿名请求（典型为前端残留会话的令牌续期轮询）会一路穿透到 FreeSql/Redis，
/// 抛「尚未配置连接」异常并以 500 污染错误日志；短路为 HTTP 200 + 业务码 401 + R 错误体后，
/// 前端按「服务端明确拒绝」清理残留会话并停止续期轮询（口径与 JwtBearer OnChallenge 一致）。
/// 判据与 FreeSqlHandle 抛错条件同源（FreeSql:ConnectionString 为空），
/// 运维直接注入连接串或安装向导写入配置后自动放行，无需读取安装状态文件。
/// 仅 Development 豁免：契约/E2E 测试宿主固定以 Development 启动且不带连接串属常态，
/// 端点需保留真实错误细节；Local 是本地发布包与安装向导演练的标准运行环境，门禁必须生效。
/// </summary>
public sealed partial class InstallGateMiddleware(
    RequestDelegate next,
    IOptionsMonitor<FreeSqlOptions> freeSql,
    IHostEnvironment environment)
{
    private const string InstallPathPrefix = "/install";
    private const string HealthPathPrefix = "/health";
    private const string OpenApiPathPrefix = "/openapi";
    private const string ScalarPathPrefix = "/scalar";

    /// <summary>稳定错误码：前端可据此与普通登录态失效区分展示。</summary>
    public const string NotInstalledErrorCode = "SYSTEM_NOT_INSTALLED";

    private const string NotInstalledMessage = "系统尚未完成初始化安装，业务接口暂不可用，请先完成安装向导";

    private int _warned;

    public async Task InvokeAsync(HttpContext context)
    {
        if (environment.IsDevelopment() || IsExempt(context.Request.Path)
            || !string.IsNullOrWhiteSpace(freeSql.CurrentValue.ConnectionString))
        {
            await next(context);
            return;
        }

        if (Interlocked.Exchange(ref _warned, 1) == 0)
        {
            Log.LogWarning1(context.RequestServices.GetRequiredService<ILogger<InstallGateMiddleware>>());
        }

        context.Response.StatusCode = StatusCodes.Status200OK;
        context.Response.ContentType = "application/json; charset=utf-8";
        await context.Response.WriteAsJsonAsync(
            R.Fail(HttpStatus.Unauthorized, NotInstalledMessage, NotInstalledErrorCode),
            context.RequestAborted);
    }

    /// <summary>
    /// 安装向导、健康探活与本地开发文档不依赖数据库，永不短路；
    /// CORS 预检在本中间件之前由 UseCors 终结，不会进入此分支。
    /// </summary>
    private static bool IsExempt(PathString path)
    {
        var value = path.Value;
        if (string.IsNullOrEmpty(value))
        {
            return false;
        }

        return value.StartsWith(InstallPathPrefix, StringComparison.OrdinalIgnoreCase)
               || value.StartsWith(HealthPathPrefix, StringComparison.OrdinalIgnoreCase)
               || value.StartsWith(OpenApiPathPrefix, StringComparison.OrdinalIgnoreCase)
               || value.StartsWith(ScalarPathPrefix, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "数据库连接尚未配置，业务接口已由未安装门禁短路（仅 /install、/health 放行），完成安装后自动恢复")]
        public static partial void LogWarning1(ILogger logger);
    }
}
