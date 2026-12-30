using System.Security.Cryptography;

using SkiaSharp;

namespace MudAdmin.Api.Captcha;

/// <summary>
/// 验证码图片渲染
/// Arial Bold 大字号、逐字波浪扭曲 + 随机旋转/缩放 + 中灰干扰圆、线、点，输出 PNG。
/// 使用 SkiaSharp（跨平台，生产 Linux 容器可用）。
/// 字形轮廓经正弦函数双向位移后呈波浪状（每个字符独立相位），并按字符取不同饱和色；
/// 内容按实际字形宽度排版并自适应字号，字符始终完整落在画布内；
/// 干扰图形绘制在字符下层且亮度高于字形，既增加机器识别难度又不遮蔽笔画。
/// </summary>
public static class CaptchaImageGenerator
{
    /// <summary>画布宽度（前端按 8:3 等比显示，改动需同步前端样式）</summary>
    public const int Width = 160;

    /// <summary>画布高度（前端按 8:3 等比显示，改动需同步前端样式）</summary>
    public const int Height = 60;

    /// <summary>初始字号，内容放不下时按比例缩小</summary>
    private const float FontSize = 56f;

    /// <summary>字号下限：配置允许超长文本时的兜底，避免字号趋零不可辨认</summary>
    private const float MinFontSize = 14f;

    /// <summary>
    /// 字形外接盒必须与画布边缘保持的最小间距：贴边即视觉上的裁切。
    /// 除测试要求的 2px 外再留 3px，吸收抗锯齿边缘与轮廓控制点边界相对实际栅格的溢出。
    /// </summary>
    private const float SafeInset = 5f;

    /// <summary>单字符随机旋转幅度（度），过大时外接盒会顶出画布且字形易粘连</summary>
    private const int RotationDegrees = 12;

    /// <summary>字符整体上下错落的垂直位移幅度（像素）</summary>
    private const float WaveAmplitude = 3f;

    /// <summary>字形轮廓波浪的横向位移幅度（像素）</summary>
    private const float WarpAmplitudeX = 2.2f;

    /// <summary>字形轮廓波浪的纵向位移幅度（像素）</summary>
    private const float WarpAmplitudeY = 1.2f;

    /// <summary>字形轮廓波浪的周期（像素）：远大于笔画宽度，只产生起伏而不撕裂字形</summary>
    private const float WarpPeriod = 16f;

    /// <summary>
    /// 单字符颜色池：白底上对比度均高于 4.5:1（大字可读），且相邻取色保证同图字符颜色互不相同。
    /// 统一使用高饱和色，与中性灰的干扰线/底纹在线索上天然分离。
    /// </summary>
    private static readonly SKColor[] TextPalette =
    [
        new(0xBF, 0x3B, 0x2B), // 砖红
        new(0xB8, 0x5C, 0x00), // 橙
        new(0x2E, 0x7D, 0x32), // 绿
        new(0x15, 0x65, 0xC0), // 蓝
        new(0x6A, 0x1B, 0x9A), // 紫
        new(0x00, 0x69, 0x5C), // 青
        new(0xAD, 0x14, 0x57), // 品红
        new(0x79, 0x55, 0x48)  // 棕
    ];

    private static readonly SKTypeface Typeface = ResolveTypeface();

    /// <summary>
    /// CI/容器环境可能没有 Arial（Linux 由 fontconfig 回退到度量不同的字体）：
    /// 取不到 Arial 时退回任意可用粗体，避免空字面导致渲染失败；
    /// 字体度量差异不再影响布局正确性（字形按精确外接盒校验，见 <see cref="DrawText"/>）。
    /// </summary>
    private static SKTypeface ResolveTypeface()
    {
        var arial = SKTypeface.FromFamilyName("Arial", SKFontStyle.Bold);
        if (arial is not null)
        {
            return arial;
        }

        return SKTypeface.FromFamilyName(null, SKFontStyle.Bold) ?? SKTypeface.Default;
    }

    /// <summary>渲染验证码文本为 PNG 字节</summary>
    public static byte[] RenderPng(string display)
    {
        var text = string.IsNullOrEmpty(display) ? "?" : display;

        using var bitmap = new SKBitmap(Width, Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using (var canvas = new SKCanvas(bitmap))
        {
            // 固定白底：不随站点暗色主题变化，深色字形始终有足够对比度
            canvas.Clear(SKColors.White);

            // 层次：浅色背景波纹 → 中灰干扰线/圆/折线/点 → 彩色波浪字形 → 浅色覆盖划痕
            DrawBackgroundWaves(canvas);
            DrawInterference(canvas);
            DrawText(canvas, text);
            DrawOverlayNoise(canvas);
        }

        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    /// <summary>
    /// 按实际字形宽度排版并绘制文本（字形轮廓先做正弦波浪位移，再叠加旋转/伸缩）。
    /// 随机参数先在布局阶段一次性确定，按每个字形变换后的精确外接盒校验是否落在安全区内：
    /// 全部通过才落笔，否则缩小字号重掷随机量。不依赖字体度量估算，任何回退字体下字形都不会贴边被裁。
    /// </summary>
    private static void DrawText(SKCanvas canvas, string text)
    {
        var size = FontSize;
        while (true)
        {
            using var font = new SKFont(Typeface, size);
            var layout = BuildGlyphLayout(font, text);
            if (!layout.Fits && size > MinFontSize)
            {
                foreach (var plan in layout.Plans)
                {
                    plan.Dispose();
                }

                size = MathF.Max(MinFontSize, size * 0.92f);
                continue;
            }

            foreach (var plan in layout.Plans)
            {
                canvas.Save();
                // 直接使用布局阶段校验过的矩阵：渲染结果与外接盒校验严格一致，
                // 不受画布 Translate/Rotate/Scale 复合顺序语义的影响
                canvas.SetMatrix(plan.Matrix);
                canvas.DrawPath(plan.WarpedPath, plan.Paint);
                canvas.Restore();
                plan.Dispose();
            }

            return;
        }
    }

    /// <summary>单次布局结果：字形绘制计划与是否全部落在安全区内</summary>
    private sealed record GlyphLayout(List<GlyphPlan> Plans, bool Fits);

    /// <summary>
    /// 布局单次尝试：逐字选定随机相位/角度/伸缩/错落，构造与绘制完全一致的复合矩阵并映射
    /// 波浪后的字形外接盒，任一字形越出安全区则整批标记为放不下。
    /// </summary>
    private static GlyphLayout BuildGlyphLayout(SKFont font, string text)
    {
        var glyphs = font.GetGlyphs(text);
        var advances = MeasureAdvances(font, text);
        var spacing = CharSpacing(font.Size);
        var totalAdvance = Sum(advances) + spacing * (advances.Length - 1);

        // 基线而非行框中心：按字形墨迹上下沿把内容视觉居中到画布中线
        font.MeasureText(text, out var inkBounds);
        var baselineY = Height / 2f - (inkBounds.Top + inkBounds.Bottom) / 2f;
        var colorStart = RandomNumberGenerator.GetInt32(0, TextPalette.Length);
        var penX = (Width - totalAdvance) / 2f;

        var plans = new List<GlyphPlan>(text.Length);
        var fits = true;
        for (var i = 0; i < text.Length; i++)
        {
            // 波浪：每个字符独立相位，轮廓本身起伏成曲线，整图无统一模板可匹配
            var phase = RandomNumberGenerator.GetInt32(0, 628) / 100f;
            using var glyphPath = font.GetGlyphPath(glyphs[i]);
            var ink = glyphPath.Bounds;
            var warpedPath = WarpPath(glyphPath, phase);

            // 相邻字符上下错落，仍围绕中线对称
            var offsetY = (float)(WaveAmplitude * Math.Sin(2 * Math.PI * i / 4));
            var angle = RandomNumberGenerator.GetInt32(-RotationDegrees, RotationDegrees + 1);
            // 随机横向伸缩 0.9~1.1：字宽不再规整，抗模板匹配
            var stretch = 0.9f + RandomNumberGenerator.GetInt32(0, 21) / 100f;

            // 与画布 Translate→Rotate(pivot)→Scale(pivot) 完全一致的复合矩阵（已实测验证）：
            // pivot 旋转/伸缩在已平移的局部坐标系中生效，字形绕自身墨迹中心变换、无位置漂移
            var matrix = SKMatrix.Concat(
                SKMatrix.Concat(
                    SKMatrix.CreateTranslation(penX, baselineY + offsetY),
                    SKMatrix.CreateRotationDegrees(angle, ink.MidX, ink.MidY)),
                SKMatrix.CreateScale(stretch, 1f, ink.MidX, ink.MidY));
            var bounds = matrix.MapRect(warpedPath.Bounds);
            if (bounds.Left < SafeInset || bounds.Top < SafeInset
                || bounds.Right > Width - SafeInset || bounds.Bottom > Height - SafeInset)
            {
                fits = false;
            }

            plans.Add(new GlyphPlan
            {
                WarpedPath = warpedPath,
                Paint = new SKPaint
                {
                    Color = TextPalette[(colorStart + i) % TextPalette.Length],
                    IsAntialias = true,
                    Style = SKPaintStyle.Fill
                },
                Matrix = matrix
            });

            penX += advances[i] + spacing;
        }

        return new GlyphLayout(plans, fits);
    }

    /// <summary>单个字形的绘制计划：布局阶段一次性确定矩阵、路径与颜色，通过校验后交由绘制阶段呈现</summary>
    private sealed class GlyphPlan : IDisposable
    {
        public required SKPath WarpedPath { get; init; }

        public required SKPaint Paint { get; init; }

        public required SKMatrix Matrix { get; init; }

        public void Dispose()
        {
            WarpedPath.Dispose();
            Paint.Dispose();
        }
    }

    /// <summary>
    /// 按正弦波位移字形轮廓的所有控制点：横向位移随 y 变化、纵向位移随 x 变化，
    /// 笔画因此起伏成波浪线（对应参考图的"手写抖动"效果）。
    /// </summary>
    private static SKPath WarpPath(SKPath source, float phase)
    {
        var result = new SKPath();
        var points = new SKPoint[4];
        using var iterator = source.CreateRawIterator();

        while (true)
        {
            var verb = iterator.Next(points);
            switch (verb)
            {
                case SKPathVerb.Move:
                    result.MoveTo(WarpPoint(points[0], phase));
                    break;
                case SKPathVerb.Line:
                    result.LineTo(WarpPoint(points[1], phase));
                    break;
                case SKPathVerb.Quad:
                    result.QuadTo(WarpPoint(points[1], phase), WarpPoint(points[2], phase));
                    break;
                case SKPathVerb.Conic:
                    result.ConicTo(WarpPoint(points[1], phase), WarpPoint(points[2], phase), iterator.ConicWeight());
                    break;
                case SKPathVerb.Cubic:
                    result.CubicTo(
                        WarpPoint(points[1], phase),
                        WarpPoint(points[2], phase),
                        WarpPoint(points[3], phase));
                    break;
                case SKPathVerb.Close:
                    result.Close();
                    break;
                default:
                    return result;
            }
        }
    }

    /// <summary>单点波浪位移（字形本地坐标，基线为 y=0）</summary>
    private static SKPoint WarpPoint(SKPoint point, float phase)
    {
        var k = 2 * MathF.PI / WarpPeriod;
        var dx = WarpAmplitudeX * MathF.Sin(k * point.Y + phase);
        var dy = WarpAmplitudeY * MathF.Sin(k * point.X * 1.3f + phase * 1.7f);
        return new SKPoint(point.X + dx, point.Y + dy);
    }

    /// <summary>字间距：随字号缩放，避免旋转后的字形彼此粘连</summary>
    private static float CharSpacing(float fontSize) => fontSize * 0.12f;

    /// <summary>逐字符步进宽度；逐字测量避免用固定字宽（如 "W"）估算导致内容溢出画布</summary>
    private static float[] MeasureAdvances(SKFont font, string text)
    {
        var advances = new float[text.Length];
        for (var i = 0; i < text.Length; i++)
        {
            advances[i] = font.MeasureText(text[i].ToString());
        }

        return advances;
    }

    private static float Sum(float[] values)
    {
        var total = 0f;
        foreach (var value in values)
        {
            total += value;
        }

        return total;
    }

    /// <summary>
    /// 干扰图形：斜线 + 圆 + 折线 + 散点 + 短划（源 drawInterfere 语义）。
    /// 线宽与颜色按"缩略到前端 40px 高度后仍可见"标定，全部内缩以免贴边被裁。
    /// </summary>
    private static void DrawInterference(SKCanvas canvas)
    {
        const int inset = 4;
        const float strokeWidth = 2f;

        // 斜线
        for (var i = 0; i < 6; i++)
        {
            using var paint = new SKPaint
            {
                Color = RandomNoiseColor(),
                Style = SKPaintStyle.Stroke,
                StrokeWidth = strokeWidth,
                IsAntialias = true
            };
            var x1 = RandomNumberGenerator.GetInt32(inset, Width - inset);
            var y1 = RandomNumberGenerator.GetInt32(inset, Height - inset);
            var x2 = RandomNumberGenerator.GetInt32(inset, Width - inset);
            var y2 = RandomNumberGenerator.GetInt32(inset, Height - inset);
            canvas.DrawLine(x1, y1, x2, y2, paint);
        }

        // 圆
        for (var i = 0; i < 3; i++)
        {
            using var paint = new SKPaint
            {
                Color = RandomNoiseColor(),
                Style = SKPaintStyle.Stroke,
                StrokeWidth = strokeWidth,
                IsAntialias = true
            };
            var radius = RandomNumberGenerator.GetInt32(7, 20);
            var cx = RandomNumberGenerator.GetInt32(radius + inset, Width - radius - inset);
            var cy = RandomNumberGenerator.GetInt32(radius + inset, Height - radius - inset);
            canvas.DrawCircle(cx, cy, radius, paint);
        }

        // 折线：多段随机折返，破坏字符分割的连续性
        for (var i = 0; i < 3; i++)
        {
            using var paint = new SKPaint
            {
                Color = RandomNoiseColor(),
                Style = SKPaintStyle.Stroke,
                StrokeWidth = 1.8f,
                StrokeJoin = SKStrokeJoin.Round,
                IsAntialias = true
            };

            var x = (float)RandomNumberGenerator.GetInt32(inset, Width - inset);
            var y = (float)RandomNumberGenerator.GetInt32(inset, Height - inset);
            using var path = new SKPath();
            path.MoveTo(x, y);

            var segments = RandomNumberGenerator.GetInt32(6, 11);
            for (var s = 0; s < segments; s++)
            {
                x = Math.Clamp(x + RandomNumberGenerator.GetInt32(-14, 15), inset, Width - inset);
                y = Math.Clamp(y + RandomNumberGenerator.GetInt32(-14, 15), inset, Height - inset);
                path.LineTo(x, y);
            }

            canvas.DrawPath(path, paint);
        }

        // 短划：零散短线，模拟噪点划痕
        for (var i = 0; i < 12; i++)
        {
            using var paint = new SKPaint
            {
                Color = RandomNoiseColor(),
                Style = SKPaintStyle.Stroke,
                StrokeWidth = 1.5f,
                StrokeCap = SKStrokeCap.Round,
                IsAntialias = true
            };
            var sx = RandomNumberGenerator.GetInt32(inset, Width - inset);
            var sy = RandomNumberGenerator.GetInt32(inset, Height - inset);
            var ex = Math.Clamp(sx + RandomNumberGenerator.GetInt32(-16, 17), inset, Width - inset);
            var ey = Math.Clamp(sy + RandomNumberGenerator.GetInt32(-8, 9), inset, Height - inset);
            canvas.DrawLine(sx, sy, ex, ey, paint);
        }

        // 散点
        for (var i = 0; i < 110; i++)
        {
            using var paint = new SKPaint
            {
                Color = RandomNoiseColor(),
                Style = SKPaintStyle.Stroke,
                StrokeWidth = 1.8f,
                StrokeCap = SKStrokeCap.Round,
                IsAntialias = true
            };
            var px = RandomNumberGenerator.GetInt32(inset, Width - inset);
            var py = RandomNumberGenerator.GetInt32(inset, Height - inset);
            canvas.DrawPoint(px, py, paint);
        }
    }

    /// <summary>背景纹理：浅灰正弦曲线 + 竖向淡线，增加画面层次但不参与识字</summary>
    private static void DrawBackgroundWaves(SKCanvas canvas)
    {
        for (var i = 0; i < 5; i++)
        {
            using var paint = new SKPaint
            {
                Color = RandomWaveColor(),
                Style = SKPaintStyle.Stroke,
                StrokeWidth = 2f,
                IsAntialias = true
            };

            var baseY = RandomNumberGenerator.GetInt32(10, Height - 10);
            var amplitude = RandomNumberGenerator.GetInt32(2, 7);
            var period = RandomNumberGenerator.GetInt32(24, 64);
            var phase = RandomNumberGenerator.GetInt32(0, 628) / 100f;

            using var path = new SKPath();
            path.MoveTo(0, baseY);
            for (var x = 2; x <= Width; x += 2)
            {
                var y = baseY + amplitude * MathF.Sin(2 * MathF.PI * x / period + phase);
                path.LineTo(x, y);
            }

            canvas.DrawPath(path, paint);
        }

        // 竖向淡线
        for (var i = 0; i < 2; i++)
        {
            using var paint = new SKPaint
            {
                Color = RandomWaveColor(),
                Style = SKPaintStyle.Stroke,
                StrokeWidth = 1.5f,
                IsAntialias = true
            };
            var x = RandomNumberGenerator.GetInt32(2, Width - 2);
            canvas.DrawLine(x, 0, x, Height, paint);
        }
    }

    /// <summary>覆盖层：字符之上再压浅色细划痕，提升机器识别难度且不遮挡阅读</summary>
    private static void DrawOverlayNoise(SKCanvas canvas)
    {
        for (var i = 0; i < 2; i++)
        {
            using var paint = new SKPaint
            {
                Color = RandomOverlayColor(),
                Style = SKPaintStyle.Stroke,
                StrokeWidth = 1f,
                IsAntialias = true
            };
            var x1 = RandomNumberGenerator.GetInt32(0, Width);
            var y = RandomNumberGenerator.GetInt32(6, Height - 6);
            var x2 = RandomNumberGenerator.GetInt32(0, Width);
            canvas.DrawLine(x1, y, x2, Height - y, paint);
        }
    }

    /// <summary>干扰颜色：中灰，缩略后仍清晰可见，且明显浅于字形（三通道 ≥110）</summary>
    private static SKColor RandomNoiseColor()
    {
        var r = (byte)RandomNumberGenerator.GetInt32(110, 166);
        var g = (byte)RandomNumberGenerator.GetInt32(110, 166);
        var b = (byte)RandomNumberGenerator.GetInt32(110, 166);
        return new SKColor(r, g, b);
    }

    /// <summary>背景波纹颜色：浅灰，弱于干扰图形</summary>
    private static SKColor RandomWaveColor()
    {
        var r = (byte)RandomNumberGenerator.GetInt32(196, 226);
        var g = (byte)RandomNumberGenerator.GetInt32(196, 226);
        var b = (byte)RandomNumberGenerator.GetInt32(196, 226);
        return new SKColor(r, g, b);
    }

    /// <summary>覆盖划痕颜色：接近白底，压在字形上只留淡淡痕迹</summary>
    private static SKColor RandomOverlayColor()
    {
        var r = (byte)RandomNumberGenerator.GetInt32(208, 234);
        var g = (byte)RandomNumberGenerator.GetInt32(208, 234);
        var b = (byte)RandomNumberGenerator.GetInt32(208, 234);
        return new SKColor(r, g, b);
    }
}
