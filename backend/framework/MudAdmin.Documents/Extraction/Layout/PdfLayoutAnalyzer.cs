using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Documents.Extraction.Layout;

/// <summary>
/// PDF 版面/表格分析（FR-A1/A2）ONNX 适配器骨架。
/// <para>
/// <b>资产自包含</b>：模型以 <c>deepdoc-models/layout.onnx</c> 随 Api 输出目录发布；缺失时
/// <see cref="IsAvailable"/> 恒为 false，<see cref="Analyze"/> 返回未应用结果并附原因，
/// 由抽取链路保持原文顺序 —— <b>绝不伪造版面结果</b>。
/// </para>
/// <para>
/// 当前仓库未纳入模型资产，推理解码尚未接线；本类型提供稳定端口与降级语义，
/// 模型注入后在此替换为 ONNX Runtime 推理实现即可，调用方无需改动（P2 资产批次）。
/// </para>
/// </summary>
public sealed partial class PdfLayoutAnalyzer(
    IOptions<AiOptions> options,
    ILogger<PdfLayoutAnalyzer> logger) : IPdfLayoutAnalyzer
{
    private static readonly object StateLock = new();
    private static bool _assetWarningLogged;

    private readonly AiRagOptions _rag = options.Value.Rag;

    /// <inheritdoc />
    public bool IsAvailable
    {
        get
        {
            if (!_rag.LayoutAnalysisEnabled)
            {
                return false;
            }
            return ResolveAssetPath() is { } path && File.Exists(path);
        }
    }

    /// <inheritdoc />
    public PdfLayoutAnalysisResult Analyze(ReadOnlyMemory<byte> content, CancellationToken ct = default)
    {
        if (content.Length == 0)
        {
            return new PdfLayoutAnalysisResult(false, "PDF 内容为空，跳过版面分析");
        }
        var path = ResolveAssetPath();
        if (path is null)
        {
            return new PdfLayoutAnalysisResult(false, "版面分析模型路径为空，已回退原文顺序");
        }
        if (!File.Exists(path))
        {
            LogAssetMissingOnce(path);
            return new PdfLayoutAnalysisResult(false,
                $"版面分析模型资产缺失（{_rag.LayoutModelPath}），已回退原文顺序");
        }

        // 资产已就绪但推理解码尚未接线：保持原文顺序，明确标注未应用，不产出伪造结果。
        return new PdfLayoutAnalysisResult(false,
            "版面分析模型已就绪，但 ONNX 推理解码尚未接线（P2 资产批次），已回退原文顺序");
    }

    private string? ResolveAssetPath()
    {
        if (string.IsNullOrWhiteSpace(_rag.LayoutModelPath))
        {
            return null;
        }
        return Path.IsPathRooted(_rag.LayoutModelPath)
            ? _rag.LayoutModelPath
            : Path.Combine(AppContext.BaseDirectory, _rag.LayoutModelPath);
    }

    private void LogAssetMissingOnce(string path)
    {
        lock (StateLock)
        {
            if (_assetWarningLogged)
            {
                return;
            }
            _assetWarningLogged = true;
        }
        Log.LayoutAssetMissing(logger, path);
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "PDF 版面/表格模型资产缺失：{Path}；版面分析整体降级为原文顺序（不伪造结果）")]
        public static partial void LayoutAssetMissing(ILogger logger, string path);
    }
}
