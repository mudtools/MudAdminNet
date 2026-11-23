namespace MudAdmin.Api.Contracts.Dtos.Auth;

/// <summary>
/// 图片验证码响应对象（对应源 CaptchaVo：captchaEnabled/uuid/img）。
/// </summary>
public sealed class CaptchaVo
{
    /// <summary>是否启用验证码</summary>
    public bool CaptchaEnabled { get; set; }

    /// <summary>验证码唯一标识（回传登录/注册用 uuid）</summary>
    public string? Uuid { get; set; }

    /// <summary>Base64 图片数据（data:image/png;base64,... 或裸 Base64，与源端一致）</summary>
    public string? Img { get; set; }

    public static CaptchaVo Disabled() => new() { CaptchaEnabled = false };

    public static CaptchaVo Of(string uuid, string imgBase64) => new()
    {
        CaptchaEnabled = true,
        Uuid = uuid,
        Img = imgBase64
    };
}
