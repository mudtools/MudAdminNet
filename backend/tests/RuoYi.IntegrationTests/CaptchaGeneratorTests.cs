using RuoYi.Api.Captcha;
using RuoYi.SharedKernel.Options;

namespace RuoYi.IntegrationTests;

/// <summary>
/// 验证码生成器（宿主程序集 RuoYi.Api）：<c>Captcha:NumberLength</c> 必须真实决定操作数位宽，
/// <c>Captcha:CharLength</c> 决定字符数；越界值走钳制而不是生成超长算式。
/// 宿主程序集测试放在 IntegrationTests（UnitTests 不引用宿主）。
/// </summary>
public sealed class CaptchaGeneratorTests
{
    private static (int A, int B) ParseOperands(string display)
    {
        var body = display.TrimEnd('=', '?');
        var index = body.IndexOfAny(['+', '-']);
        Assert.True(index > 0, $"算式格式不符合预期：{display}");
        return (int.Parse(body[..index]), int.Parse(body[(index + 1)..]));
    }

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

            var (a, b) = ParseOperands(display);
            Assert.InRange(a, 1, maxOperand);
            Assert.InRange(b, 1, maxOperand);
            // 减法保证非负可解：答案必须等于算式结果
            var expected = display.Contains('+', StringComparison.Ordinal) ? a + b : Math.Abs(a - b);
            Assert.Equal(expected.ToString(), answer);
        }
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
}
