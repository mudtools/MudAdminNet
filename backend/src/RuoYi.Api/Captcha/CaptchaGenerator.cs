using System.Security.Cryptography;

using RuoYi.SharedKernel.Options;

using SkiaSharp;

namespace RuoYi.Api.Captcha;

/// <summary>
/// 验证码内容生成（对应源 hutool CaptchaGenerator：math=MathGenerator、其他=RandomGenerator）。
/// math 类型：生成「[a][+|-][b]=?」算式，缓存值为计算结果（源端 SpEL 求值）；字符验证码遇 i/l/o/0/1 等易混字符剔除。
/// </summary>
public static class CaptchaCodeGenerator
{
    /// <summary>字符池（源 hutool RandomGenerator 默认池，剔除易混字符）</summary>
    private const string CharPool = "abcdefghjkmnpqrstuvwxyzABCDEFGHJKLMNPQRSTUVWXYZ23456789";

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
            var (a, b, op) = (RandomNumberGenerator.GetInt32(1, maxOperand + 1),
                RandomNumberGenerator.GetInt32(1, maxOperand + 1),
                RandomNumberGenerator.GetInt32(0, 2) == 0 ? '+' : '-');
            // 减法保证非负结果（源端 SpEL 对算式求值同样要求非负可解）
            var answer = op == '+'
                ? a + b
                : (a >= b ? a - b : b - a);
            if (op == '-' && a < b)
            {
                (a, b) = (b, a);
            }
            display = $"{a}{op}{b}=?";
            expectedAnswer = answer.ToString();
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

/// <summary>
/// 验证码图片渲染（对应源 hutool WaveAndCircleCaptcha：160×60、透明底、
/// Arial Bold 45、正弦波浪 + 随机旋转 + 干扰圆/线/点，输出 PNG）。
/// 使用 SkiaSharp（跨平台，生产 Linux 容器可用）。
/// </summary>
public static class CaptchaImageGenerator
{
    private const int Width = 160;
    private const int Height = 60;
    private const int FontSize = 45;

    private static readonly SKTypeface Typeface = SKTypeface.FromFamilyName("Arial", SKFontStyle.Bold);

    /// <summary>渲染验证码文本为 PNG 字节</summary>
    public static byte[] RenderPng(string display)
    {
        using var bitmap = new SKBitmap(Width, Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Transparent);

            var font = new SKFont(Typeface, FontSize);
            var charWidth = font.MeasureText("W"); // 近似每字符宽度（等宽步进）
            var xStart = (Width - charWidth * display.Length) / 2f;
            var midY = Height / 2f;

            for (var i = 0; i < display.Length; i++)
            {
                // 波长 14、幅值 6：相邻字符相位平滑（源端正弦干扰语义）
                var offsetY = (float)(6 * Math.Sin(2 * Math.PI * i / 4));
                var angle = RandomNumberGenerator.GetInt32(-20, 21); // 每字符随机旋转 ±20°

                using var paint = new SKPaint
                {
                    Color = RandomColor(),
                    IsAntialias = true,
                    Style = SKPaintStyle.Fill
                };

                canvas.Save();
                canvas.Translate(xStart + i * charWidth + charWidth / 2f, midY + offsetY);
                canvas.RotateDegrees(angle);
                canvas.DrawText(display[i].ToString(), 0, 0, font, paint);
                canvas.Restore();
            }

            DrawInterference(canvas);
        }

        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    /// <summary>干扰图形：圆/弧线 + 直线 + 散点（源 drawInterfere 语义）</summary>
    private static void DrawInterference(SKCanvas canvas)
    {
        // 圆与弧线
        for (var i = 0; i < 3; i++)
        {
            using var paint = new SKPaint
            {
                Color = RandomColor(),
                Style = SKPaintStyle.Stroke,
                StrokeWidth = 1.5f,
                IsAntialias = true
            };
            var radius = RandomNumberGenerator.GetInt32(10, 40);
            var cx = RandomNumberGenerator.GetInt32(0, Width);
            var cy = RandomNumberGenerator.GetInt32(0, Height);
            canvas.DrawCircle(cx, cy, radius, paint);
        }

        // 直线
        for (var i = 0; i < 2; i++)
        {
            using var paint = new SKPaint
            {
                Color = RandomColor(),
                Style = SKPaintStyle.Stroke,
                StrokeWidth = 1f,
                IsAntialias = true
            };
            var x1 = RandomNumberGenerator.GetInt32(0, Width);
            var y1 = RandomNumberGenerator.GetInt32(0, Height);
            var x2 = RandomNumberGenerator.GetInt32(0, Width);
            var y2 = RandomNumberGenerator.GetInt32(0, Height);
            canvas.DrawLine(x1, y1, x2, y2, paint);
        }

        // 散点
        for (var i = 0; i < 30; i++)
        {
            using var paint = new SKPaint
            {
                Color = RandomColor(),
                Style = SKPaintStyle.Fill,
                IsAntialias = true
            };
            var px = RandomNumberGenerator.GetInt32(0, Width);
            var py = RandomNumberGenerator.GetInt32(0, Height);
            canvas.DrawPoint(px, py, paint);
        }
    }

    private static SKColor RandomColor()
    {
        // 深色前景（验证码可读性），与源端随机色语义对齐
        var r = (byte)RandomNumberGenerator.GetInt32(20, 120);
        var g = (byte)RandomNumberGenerator.GetInt32(20, 120);
        var b = (byte)RandomNumberGenerator.GetInt32(20, 120);
        return new SKColor(r, g, b);
    }
}