namespace MudAdmin.SharedKernel.Options;

/// <summary>
/// 图片验证码渲染配置（对应源 CaptchaProperties 的 type/numberLength/charLength）。
/// 是否启用验证码的唯一开关是 <see cref="AuthOptions.CaptchaEnabled"/>，本类只描述"怎么画"。
/// </summary>
public sealed class CaptchaOptions
{
    /// <summary>验证码类型（math 数学运算 / 其他=随机字符）</summary>
    public string Type { get; set; } = "math";

    /// <summary>数字运算位数（math 类型；操作数上限 = 10^位数 - 1，默认 1 位加/减/乘）</summary>
    public int NumberLength { get; set; } = 1;

    /// <summary>字符长度（字符类型，源 charLength）</summary>
    public int CharLength { get; set; } = 4;
}
