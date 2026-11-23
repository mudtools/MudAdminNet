using FreeSql;

using Microsoft.Extensions.Logging;

using RuoYi.Domain.System;

namespace RuoYi.Infrastructure.Identity;

/// <summary>
/// 登录成功回写 <c>sys_user.login_ip/login_date</c>（对应源 updateLoginInfo）。
/// 不走仓储聚合与乐观锁：登录信息属审计性字段，失败不得阻断登录。
/// </summary>
internal static partial class LoginRecordWriter
{
    public static async Task RecordAsync(IFreeSql fsql, SysUser user, string? ip, ILogger logger,
        CancellationToken ct)
    {
        try
        {
            await fsql.Update<SysUser>()
                .Where(a => a.UserId == user.UserId)
                .Set(a => a.LoginIp, ip)
                .Set(a => a.LoginDate, DateTime.UtcNow)
                .ExecuteAffrowsAsync(ct);
        }
        catch (Exception ex)
        {
            Log.LogWarning1(logger, ex, user.UserName);
        }
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "最后登录信息回写失败（不影响登录）：user={UserName}")]
        public static partial void LogWarning1(ILogger logger, Exception exception, string userName);

    }
}
