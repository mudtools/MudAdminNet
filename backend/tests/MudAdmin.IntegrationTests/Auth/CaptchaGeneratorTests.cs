using System.Globalization;

using MudAdmin.Api.Captcha;
using MudAdmin.SharedKernel.Options;

using SkiaSharp;

namespace MudAdmin.IntegrationTests.Auth;

/// <summary>
/// 验证码生成器（宿主程序集 MudAdmin.Api）：<c>Captcha:NumberLength</c> 必须真实决定操作数位宽，
/// <c>Captcha:CharLength</c> 决定字符数；越界值走钳制而不是生成超长算式。
/// 宿主程序集测试放在 IntegrationTests（UnitTests 不引用宿主）。
/// </summary>
[Trait("Category", "Component")]
public sealed class CaptchaGeneratorTests
{
    private static readonly char[] MathOperators = ['+', '-', '×'];

    private static (int A, int B, char Op) ParseEquation(string display)
    {
        var body = display.TrimEnd('=', '?');
        var index = body.IndexOfAny(['+', '-', '×', '*']);
        Assert.True(index > 0, $"算式格式不符合预期：{display}");
        var op = body[index] == '*' ? '×' : body[index];
        return (int.Parse(body[..index], CultureInfo.InvariantCulture),
            int.Parse(body[(index + 1)..], CultureInfo.InvariantCulture), op);
    }

    private static int ExpectedAnswer(int a, int b, char op) => op switch
    {
        '+' => a + b,
        '-' => a - b,
        _ => a * b
    };

    [Theory]
    [InlineData(1, 9)]
    [InlineData(2, 99)]
    [InlineData(3, 999)]
    public void 数学验证码操作数位宽应与配置一致(int numberLength, int maxOperand)
    {
        var options = new CaptchaOptions { Type = "math", NumberLength = numberLength };

        for (var i = 0; i < 50; i++)
        {
            CaptchaCodeGenerator.Generate(options, out var display, out var answer);

            var (a, b, op) = ParseEquation(display);
            Assert.InRange(a, 1, maxOperand);
            Assert.InRange(b, 1, maxOperand);
            Assert.Contains(op, MathOperators);
            // 减法保证非负可解：答案必须等于算式结果
            Assert.Equal(ExpectedAnswer(a, b, op).ToString(CultureInfo.InvariantCulture), answer);
        }
    }

    [Fact]
    public void 默认配置应为1位数加减乘()
    {
        var options = new CaptchaOptions();
        Assert.Equal("math", options.Type);
        Assert.Equal(1, options.NumberLength);

        var seen = new HashSet<char>();
        for (var i = 0; i < 300; i++)
        {
            CaptchaCodeGenerator.Generate(options, out var display, out var answer);

            var (a, b, op) = ParseEquation(display);
            Assert.InRange(a, 1, 9);
            Assert.InRange(b, 1, 9);
            seen.Add(op);
            Assert.Equal(ExpectedAnswer(a, b, op).ToString(CultureInfo.InvariantCulture), answer);
        }

        // 三种运算符都要能出现：1 位加、减、乘
        Assert.Equal(MathOperators.Order(), seen.Order());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-3)]
    [InlineData(9)]
    public void 越界位数应被钳制不越界(int numberLength)
    {
        var clamped = Math.Clamp(numberLength, 1, 3);
        Assert.Equal(CaptchaCodeGenerator.MaxOperandFor(clamped), CaptchaCodeGenerator.MaxOperandFor(numberLength));
        Assert.InRange(CaptchaCodeGenerator.MaxOperandFor(numberLength), 9, 999);
    }

    [Fact]
    public void 字符验证码长度应等于CharLength()
    {
        var options = new CaptchaOptions { Type = "char", CharLength = 6 };

        CaptchaCodeGenerator.Generate(options, out var display, out var answer);

        Assert.Equal(6, display.Length);
        Assert.Equal(display, answer);
    }

    [Theory]
    [InlineData("8+6=")]
    [InlineData("9×9=")]
    [InlineData("7-3=")]
    [InlineData("999-999=")]
    [InlineData("Wxyz9")]
    public void 验证码图片应完整容纳文本且不贴边(string display)
    {
        // 字符颜色/旋转/干扰都是随机的，多轮覆盖不同随机组合
        for (var round = 0; round < 20; round++)
        {
            var png = CaptchaImageGenerator.RenderPng(display);

            // PNG 魔数：确认返回的是可被浏览器 <img> 直接渲染的图片
            Assert.Equal(0x89, png[0]);
            Assert.Equal((byte)'P', png[1]);
            Assert.Equal((byte)'N', png[2]);
            Assert.Equal((byte)'G', png[3]);

            using var bitmap = SKBitmap.Decode(png);
            Assert.NotNull(bitmap);
            Assert.Equal(CaptchaImageGenerator.Width, bitmap.Width);
            Assert.Equal(CaptchaImageGenerator.Height, bitmap.Height);

            var (minX, minY, maxX, maxY) = TextBounds(bitmap);

            // 字形必须完整落在画布内：贴边即代表被裁切（用户可见的残缺验证码）
            Assert.True(minX >= 2, $"「{display}」左侧字形贴边被裁（minX={minX}）");
            Assert.True(minY >= 2, $"「{display}」顶部字形贴边被裁（minY={minY}）");
            Assert.True(maxX <= bitmap.Width - 3, $"「{display}」右侧字形贴边被裁（maxX={maxX}）");
            Assert.True(maxY <= bitmap.Height - 3, $"「{display}」底部字形贴边被裁（maxY={maxY}）");

            // 字形不应缩成画布中间一小团：横向铺开需接近可用宽度
            Assert.True(maxX - minX >= bitmap.Width / 2,
                $"「{display}」字形过窄（跨度={maxX - minX}），字号自适应可能过度缩小");
        }
    }

    /// <summary>统计彩色字形像素的包围盒（白底、灰色干扰与底纹不计入，避免掩盖裁切问题）</summary>
    private static (int MinX, int MinY, int MaxX, int MaxY) TextBounds(SKBitmap bitmap)
    {
        var (minX, minY, maxX, maxY) = (bitmap.Width, bitmap.Height, -1, -1);
        for (var y = 0; y < bitmap.Height; y++)
        {
            for (var x = 0; x < bitmap.Width; x++)
            {
                var color = bitmap.GetPixel(x, y);
                // 字形取高饱和彩色（通道极差大）；白底、中灰干扰与浅色底纹/划痕均为中性灰，据此区分
                var maxChannel = Math.Max(color.Red, Math.Max(color.Green, color.Blue));
                var minChannel = Math.Min(color.Red, Math.Min(color.Green, color.Blue));
                if (maxChannel - minChannel < 35)
                {
                    continue;
                }

                minX = Math.Min(minX, x);
                minY = Math.Min(minY, y);
                maxX = Math.Max(maxX, x);
                maxY = Math.Max(maxY, y);
            }
        }

        Assert.True(maxX >= 0, "验证码图片中没有字形像素");
        return (minX, minY, maxX, maxY);
    }
}
