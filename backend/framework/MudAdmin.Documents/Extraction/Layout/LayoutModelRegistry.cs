using Microsoft.Extensions.Logging;

using Sdcb.SimdPaddleOCR;
using Sdcb.SimdPaddleOCR.Models.DocLayoutV4;
using Sdcb.SimdPaddleOCR.Models.TableClassification;
using Sdcb.SimdPaddleOCR.Models.TableStructure;

namespace MudAdmin.Documents.Extraction.Layout;

/// <summary>
/// 版面模型登记器：持有 <see cref="LayoutLoad"/> 的一次性懒加载与三个模型的释放。
/// 部分失败语义保持原样：layout 加载失败 → 整体不可用；table / classifier 失败只降级对应能力。
/// </summary>
internal sealed partial class LayoutModelRegistry : IDisposable
{
    private readonly Lazy<LayoutLoad> _load;

    public LayoutModelRegistry(ILogger logger)
    {
        _load = new Lazy<LayoutLoad>(() => LoadModels(logger), LazyThreadSafetyMode.ExecutionAndPublication);
    }

    /// <summary>版面模型是否可用（layout 加载成功即视为可用，table/classifier 缺失走降级）。</summary>
    public bool IsAvailable => _load.Value.Layout is not null;

    /// <summary>加载失败原因；可用时为 <c>null</c>。</summary>
    public string? Reason => _load.Value.Reason;

    /// <summary>加载结果快照（首次访问触发一次性加载）。</summary>
    public LayoutLoad Load => _load.Value;

    /// <inheritdoc />
    public void Dispose()
    {
        if (!_load.IsValueCreated)
        {
            return;
        }
        _load.Value.Layout?.Dispose();
        _load.Value.Table?.Dispose();
        _load.Value.Classifier?.Dispose();
    }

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

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "版面模型加载失败，版面分析整体降级为纯文本（不伪造结果）")]
        public static partial void LayoutLoadFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "表格结构模型加载失败，表格区域保持纯文本行拼接")]
        public static partial void TableLoadFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "表格有线/无线分类模型加载失败，表格类型记为 Unknown")]
        public static partial void TableClassifierLoadFailed(ILogger logger, Exception exception);
    }
}
