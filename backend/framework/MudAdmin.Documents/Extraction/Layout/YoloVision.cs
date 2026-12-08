using SkiaSharp;

namespace MudAdmin.Documents.Extraction.Layout;

/// <summary>YOLO 检测框（页面坐标：pt，左上原点，y 向下）。</summary>
internal sealed record YoloBox(int ClassId, float Score, float Left, float Top, float Right, float Bottom)
{
    public float Width => Right - Left;

    public float Height => Bottom - Top;

    public float Area => Math.Max(0, Width) * Math.Max(0, Height);

    public static float Intersection(YoloBox a, YoloBox b)
        => Math.Max(0, Math.Min(a.Right, b.Right) - Math.Max(a.Left, b.Left))
           * Math.Max(0, Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Top, b.Top));

    public static float IoU(YoloBox a, YoloBox b)
    {
        var intersection = Intersection(a, b);
        var union = a.Area + b.Area - intersection;
        return union <= 0 ? 0 : intersection / union;
    }
}

/// <summary>letterbox 后的模型输入与坐标还原参数。</summary>
/// <param name="Tensor">CHW float 张量（RGB，0~1）。</param>
/// <param name="Scale">原图 → 模型输入的等比缩放系数。</param>
/// <param name="PadX">左侧灰边宽度（模型输入像素）。</param>
/// <param name="PadY">上方灰边高度（模型输入像素）。</param>
internal sealed record YoloInput(float[] Tensor, int Size, float Scale, float PadX, float PadY);

/// <summary>
/// YOLO 预处理/后处理（FR-A1/A2 共用）：
/// letterbox（114 灰边、等比缩放、/255、CHW），以及 YOLOv10 端到端 [1,N,6] 与
/// YOLOv8 锚点式 [1,4+C,Anchor] 两种输出解码。所有输出框都还原到<b>页面坐标</b>。
/// </summary>
internal static class YoloVision
{
    public const float PadValue = 114f;
    private const float NmsIouThreshold = 0.45f;

    /// <summary>等比缩放并居中到 <paramref name="size"/>×<paramref name="size"/> 的灰底画布。</summary>
    public static YoloInput Letterbox(SKBitmap source, int size)
    {
        using var target = new SKBitmap(size, size, SKColorType.Rgba8888, SKAlphaType.Opaque);
        using (var canvas = new SKCanvas(target))
        {
            canvas.Clear(new SKColor(114, 114, 114));
            var scale = Math.Min(size / (float)source.Width, size / (float)source.Height);
            var drawWidth = source.Width * scale;
            var drawHeight = source.Height * scale;
            var padX = (size - drawWidth) / 2f;
            var padY = (size - drawHeight) / 2f;
            using var image = SKImage.FromBitmap(source);
            canvas.DrawImage(image, new SKRect(padX, padY, padX + drawWidth, padY + drawHeight),
                new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));
        }

        var pixels = target.GetPixelSpan();
        var tensor = new float[3 * size * size];
        var plane = size * size;
        for (var i = 0; i < plane; i++)
        {
            var offset = i * 4;
            tensor[i] = pixels[offset] / 255f;
            tensor[plane + i] = pixels[offset + 1] / 255f;
            tensor[2 * plane + i] = pixels[offset + 2] / 255f;
        }

        var fitted = Math.Min(size / (float)source.Width, size / (float)source.Height);
        return new YoloInput(tensor, size, fitted,
            (size - source.Width * fitted) / 2f,
            (size - source.Height * fitted) / 2f);
    }

    /// <summary>
    /// YOLOv10 端到端输出 [1,N,6]（x1,y1,x2,y2,score,class，已内含 NMS）。
    /// </summary>
    public static List<YoloBox> DecodeEndToEnd(ReadOnlySpan<float> output, int rows, int columns,
        YoloInput input, float threshold, float width, float height)
    {
        var boxes = new List<YoloBox>();
        if (columns < 6)
        {
            return boxes;
        }
        for (var row = 0; row < rows; row++)
        {
            var offset = row * columns;
            var score = output[offset + 4];
            if (score < threshold)
            {
                continue;
            }
            var box = Unmap(input,
                output[offset], output[offset + 1], output[offset + 2], output[offset + 3],
                width, height);
            if (box is not null)
            {
                boxes.Add(box with { ClassId = (int)MathF.Round(output[offset + 5]), Score = score });
            }
        }
        return boxes;
    }

    /// <summary>
    /// YOLOv8 输出 [1,4+C,Anchor]（cx,cy,w,h + 逐类分数），按类做 NMS(0.45) 后还原坐标。
    /// </summary>
    public static List<YoloBox> DecodeAnchorBased(ReadOnlySpan<float> output, int channels, int anchors,
        int classCount, YoloInput input, float threshold, float width, float height)
    {
        var candidates = new List<YoloBox>();
        for (var anchor = 0; anchor < anchors; anchor++)
        {
            var bestClass = -1;
            var bestScore = threshold;
            for (var classId = 0; classId < classCount; classId++)
            {
                var score = output[(4 + classId) * anchors + anchor];
                if (score >= bestScore)
                {
                    bestScore = score;
                    bestClass = classId;
                }
            }
            if (bestClass < 0)
            {
                continue;
            }
            var cx = output[anchor];
            var cy = output[anchors + anchor];
            var w = output[2 * anchors + anchor];
            var h = output[3 * anchors + anchor];
            var box = Unmap(input, cx - w / 2, cy - h / 2, cx + w / 2, cy + h / 2, width, height);
            if (box is not null)
            {
                candidates.Add(box with { ClassId = bestClass, Score = bestScore });
            }
        }

        // 逐类 NMS：表格结构各类框互不抑制
        var kept = new List<YoloBox>(candidates.Count);
        foreach (var group in candidates.GroupBy(box => box.ClassId))
        {
            var ordered = group.OrderByDescending(box => box.Score).ToList();
            foreach (var candidate in ordered)
            {
                if (kept.All(keep => keep.ClassId != candidate.ClassId || YoloBox.IoU(keep, candidate) < NmsIouThreshold))
                {
                    kept.Add(candidate);
                }
            }
        }
        return kept;
    }

    /// <summary>模型输入像素框 → 页面坐标；空框/越界框返回 null。</summary>
    private static YoloBox? Unmap(YoloInput input, float x1, float y1, float x2, float y2,
        float width, float height)
    {
        if (input.Scale <= 0)
        {
            return null;
        }
        var left = Math.Clamp((MathF.Min(x1, x2) - input.PadX) / input.Scale, 0, width);
        var top = Math.Clamp((MathF.Min(y1, y2) - input.PadY) / input.Scale, 0, height);
        var right = Math.Clamp((MathF.Max(x1, x2) - input.PadX) / input.Scale, 0, width);
        var bottom = Math.Clamp((MathF.Max(y1, y2) - input.PadY) / input.Scale, 0, height);
        if (right - left < 1 || bottom - top < 1)
        {
            return null;
        }
        return new YoloBox(-1, 0, left, top, right, bottom);
    }
}
