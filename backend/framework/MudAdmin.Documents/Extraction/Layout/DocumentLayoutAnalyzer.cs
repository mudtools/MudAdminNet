using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.SharedKernel.Options;

using SkiaSharp;

using Sdcb.SimdPaddleOCR;
using Sdcb.SimdPaddleOCR.Models.DocLayoutV4;
using Sdcb.SimdPaddleOCR.Models.TableClassification;
using Sdcb.SimdPaddleOCR.Models.TableStructure;

namespace MudAdmin.Documents.Extraction.Layout;

/// <summary>
/// 版面/表格分析（docs/需求说明-06-AI知识库.md）：SimdPaddleOCR 3.0 内置模型适配器。
/// 输入是光栅而非 PDF：渲染由 <c>IDocumentPageRenderer</c> 唯一负责；不自开 PdfPig、不自渲染（旧 144 DPI 二次渲染与 OCR 渲染器 DPI 不一致，同一页付两遍 CPU）。
/// 输出区域语义 + 模型阅读顺序 <c>Order</c> + 表格网格（含有线/无线分类）；坐标为显示坐标，方向校正过的页由调用方先逆映射，本类不感知旋转。
/// 模型加载失败或单页推理异常返回 <c>null</c>，由调用方按纯文本处理并注记，绝不返回“空的成功结构”。
/// </summary>
public sealed partial class DocumentLayoutAnalyzer : IDocumentLayoutAnalyzer, IDisposable
{
    private readonly AiRagOptions _rag;
    private readonly DocumentLayoutProfile _profile;
    private readonly SemaphoreSlim _gate;
    private readonly Lazy<LayoutLoad> _load;
    private readonly TableDetector _tableDetector;
    private readonly ILogger<DocumentLayoutAnalyzer> _logger;

    public DocumentLayoutAnalyzer(IOptions<AiOptions> options, ILogger<DocumentLayoutAnalyzer> logger)
    {
        _rag = options.Value.Rag;
        _profile = DocumentExtractionLimitsFactory.BuildLayoutProfile(_rag);
        _logger = logger;
        // 版面/表结构常驻约 0.65–0.9 GB 且 CPU 密集，必须独立于 OCR 页并发限流（docs/需求说明-06-AI知识库.md D3）
        var concurrency = Math.Clamp(_profile.Concurrency, 1, 4);
        _gate = new SemaphoreSlim(concurrency, concurrency);
        _load = new Lazy<LayoutLoad>(() => LoadModels(logger), LazyThreadSafetyMode.ExecutionAndPublication);
        _tableDetector = new TableDetector(logger);
    }

    /// <inheritdoc />
    public bool IsAvailable => _rag.LayoutAnalysisEnabled && _load.Value.Layout is not null;

    /// <inheritdoc />
    public string? UnavailableReason => _rag.LayoutAnalysisEnabled
        ? _load.Value.Reason
        : "版面分析已由部署关闭";

    /// <inheritdoc />
    public async Task<DocumentLayoutPage?> AnalyzeAsync(DocumentPageImage page, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(page);
        if (!_rag.LayoutAnalysisEnabled || !page.HasGeometry)
        {
            return null;
        }
        var load = _load.Value;
        if (load.Layout is null)
        {
            return null;
        }

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            // 同步推理（P/Invoke）占住线程池线程，但并发度由闸门限制，不随页面 worker 线性放大
            return await Task.Run(() => Detect(page, load, ct), ct).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private DocumentLayoutPage? Detect(DocumentPageImage page, LayoutLoad load, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        using var decoded = BitmapOps.Decode(page.Bytes);
        if (decoded is null)
        {
            return null;
        }
        using var bitmap = BitmapOps.ToOpaqueBgra(decoded);
        try
        {
            var pixels = bitmap.GetPixelSpan();
            var result = load.Layout!.Analyze(pixels, bitmap.Width, bitmap.Height,
                bitmap.RowBytes, ImagePixelFormat.Bgra32);
            // 分数阈值：低于阈值的区域视为噪声丢弃，避免把弱检测结果当结构用
            var detected = result.Regions
                .Where(region => region.Score >= _profile.ScoreThreshold)
                .ToArray();
            if (detected.Length == 0)
            {
                return null;
            }

            // 渲染像素 → 页面 pt（左上原点、y 向下）
            var ptPerPixel = page.PageWidth / bitmap.Width;
            var regions = detected
                .Select(region => MapRegion(region, ptPerPixel))
                .ToList();
            LayoutLabelMapper.RelabelFigureTitles(regions);

            var notes = new List<string>(2);
            var tables = load.Table is null
                ? null
                : _tableDetector.Detect(new TableDetectionContext(pixels, bitmap, detected, ptPerPixel,
                    result.Deformation, notes), load, regions, _profile.MaxTablesPerPage, page.Page, ct);
            return new DocumentLayoutPage(page.Page, regions, tables,
                notes.Count == 0 ? null : string.Join(';', notes));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            // 单页推理失败：该页按纯文本处理，其余页不受影响
            Log.PageFailed(_logger, page.Page, exception);
            return null;
        }
    }

    /// <summary>模型区域 → 契约区域（保留原标签供诊断）。</summary>
    private static DocumentLayoutRegion MapRegion(PaddleOcrLayoutRegion region, double ptPerPixel)
        => new(LayoutLabelMapper.MapLabel(region.Label), region.Label, region.Score,
            region.X1 * ptPerPixel, region.Y1 * ptPerPixel,
            region.X2 * ptPerPixel, region.Y2 * ptPerPixel,
            region.Order > 0 ? region.Order : null);

    private static LayoutLoad LoadModels(ILogger logger)
    {
        PaddleOcrLayoutDetector? layout = null;
        try
        {
            using var stream = DocLayoutV4Model.OpenRead();
            layout = new PaddleOcrLayoutDetector(stream,
                new PaddleOcrLayoutDetectorOptions { Labels = DocLayoutV4Model.Labels });
        }
        catch (Exception exception)
        {
            Log.LayoutLoadFailed(logger, exception);
            return new LayoutLoad(null, null, null, $"版面模型加载失败：{exception.Message}");
        }

        PaddleOcrTableStructureRecognizer? table = null;
        try
        {
            using var stream = TableStructureModel.OpenRead();
            table = new PaddleOcrTableStructureRecognizer(stream, TableStructureModel.ReadDictionary());
        }
        catch (Exception exception)
        {
            Log.TableLoadFailed(logger, exception);
        }

        PaddleOcrTableClassifier? classifier = null;
        try
        {
            using var stream = TableClassificationModel.OpenRead();
            classifier = new PaddleOcrTableClassifier(stream, new PaddleOcrTableClassifierOptions());
        }
        catch (Exception exception)
        {
            // 分类器只用于诊断与退化判定：缺失不影响结构识别
            Log.TableClassifierLoadFailed(logger, exception);
        }
        return new LayoutLoad(layout, table, classifier, null);
    }

    public void Dispose()
    {
        if (!_load.IsValueCreated)
        {
            return;
        }
        _load.Value.Layout?.Dispose();
        _load.Value.Table?.Dispose();
        _load.Value.Classifier?.Dispose();
        _gate.Dispose();
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "版面模型加载失败，版面分析整体降级为纯文本（不伪造结果）")]
        public static partial void LayoutLoadFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "表格结构模型加载失败，表格区域保持纯文本行拼接")]
        public static partial void TableLoadFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "表格有线/无线分类模型加载失败，表格类型记为 Unknown")]
        public static partial void TableClassifierLoadFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "第 {Page} 页版面分析失败，该页按纯文本处理")]
        public static partial void PageFailed(ILogger logger, int page, Exception exception);

    }
}
