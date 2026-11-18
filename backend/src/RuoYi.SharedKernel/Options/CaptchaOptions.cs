namespace RuoYi.SharedKernel.Options;

/// <summary>
/// 图片验证码配置（对应源 CaptchaProperties：enable/type/numberLength/charLength）。
/// </summary>
public sealed class CaptchaOptions
{
    /// <summary>是否启用验证码（源 captcha.enable）</summary>
    public bool Enable { get; set; } = true;

    /// <summary>验证码类型（math 数学运算 / 其他=随机字符）</summary>
    public string Type { get; set; } = "math";

    /// <summary>数字运算长度（math 类型，源 numberLength）</summary>
    public int NumberLength { get; set; } = 2;

    /// <summary>字符长度（字符类型，源 charLength）</summary>
    public int CharLength { get; set; } = 4;
}