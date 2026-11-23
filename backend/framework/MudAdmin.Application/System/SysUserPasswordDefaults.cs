using MudAdmin.Application.System.Ports;

namespace MudAdmin.Application.System;

/// <summary>
/// 用户密码缺省值（源 sys.user.initPassword 配置）：
/// 新增用户与导入用户共用同一回退逻辑，配置缺失时兜底 "123456"（源端依赖配置存在，缺失等价于默认口令）。
/// </summary>
internal static class SysUserPasswordDefaults
{
    /// <summary>初始化密码配置键（源 sys.user.initPassword）</summary>
    public const string InitPasswordKey = "sys.user.initPassword";

    /// <summary>配置缺失时的兜底密码</summary>
    public const string DefaultInitPassword = "123456";

    /// <summary>读取初始密码：配置缺失或空白时回退默认口令</summary>
    public static async Task<string> GetInitPasswordAsync(ISysConfigRepository configRepository,
        CancellationToken ct = default)
    {
        var value = (await configRepository.GetByKeyAsync(InitPasswordKey, ct))?.ConfigValue;
        return string.IsNullOrWhiteSpace(value) ? DefaultInitPassword : value!;
    }
}