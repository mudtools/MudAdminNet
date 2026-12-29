using System.Globalization;
using System.Security.Cryptography;

using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Api.Captcha;

/// <summary>
/// 验证码内容生成。
/// math 类型：生成「[a][运算符][b]=」算式（不显示问号），运算符取加、减、乘，缓存值为计算结果；
/// 字符验证码遇 i/l/o/0/1 等易混字符剔除。
/// </summary>
public static class CaptchaCodeGenerator
{
    /// <summary>字符池（源 hutool RandomGenerator 默认池，剔除易混字符）</summary>
    private const string CharPool = "abcdefghjkmnpqrstuvwxyzABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    /// <summary>算式运算符：加、减、乘（减号保证被减数不小于减数，避免负数答案）</summary>
    private static readonly char[] Operators = ['+', '-', '×'];

    /// <summary>操作数上限：numberLength 位以内随机数（钳制 1-3 位，避免 10^9 量级算式溢出可读性）</summary>
    internal static int MaxOperandFor(int numberLength)
        => (int)Math.Pow(10, Math.Clamp(numberLength, 1, 3)) - 1;

    /// <summary>
    /// 生成验证码。
    /// </summary>
    /// <param name="options">验证码配置</param>
    /// <param name="display">图片上显示的文本（算式或字符）</param>
    /// <param name="expectedAnswer">校验答案（缓存值；字符类型与显示一致，算式类型为计算结果）</param>
    public static void Generate(CaptchaOptions options, out string display, out string expectedAnswer)
    {
        if (string.Equals(options.Type, "math", StringComparison.OrdinalIgnoreCase))
        {
            var maxOperand = MaxOperandFor(options.NumberLength);
            var a = RandomNumberGenerator.GetInt32(1, maxOperand + 1);
            var b = RandomNumberGenerator.GetInt32(1, maxOperand + 1);
            var op = Operators[RandomNumberGenerator.GetInt32(0, Operators.Length)];

            // 减法保证非负结果（源端 SpEL 对算式求值同样要求非负可解）
            if (op == '-' && a < b)
            {
                (a, b) = (b, a);
            }

            var answer = op switch
            {
                '+' => a + b,
                '-' => a - b,
                _ => a * b
            };

            // 只显示算式与等号，不显示问号：输入框本身即答案位置
            display = $"{a}{op}{b}=";
            expectedAnswer = answer.ToString(CultureInfo.CurrentCulture);
        }
        else
        {
            var chars = new char[Math.Max(1, options.CharLength)];
            Span<byte> buffer = stackalloc byte[4];
            for (var i = 0; i < chars.Length; i++)
            {
                RandomNumberGenerator.Fill(buffer);
                var index = BitConverter.ToUInt32(buffer) % (uint)CharPool.Length;
                chars[i] = CharPool[(int)index];
            }
            display = new string(chars);
            expectedAnswer = display;
        }
    }
}
