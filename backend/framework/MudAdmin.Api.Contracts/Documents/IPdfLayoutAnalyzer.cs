namespace MudAdmin.Api.Contracts.Documents;

/// <summary>
/// PDF 版面/表格分析端口（FR-A1/A2）。模型资产缺失时必须整体降级为
/// <see cref="PdfLayoutAnalysisResult.Applied"/> = false，<b>绝不伪造版面结果</b>。
/// </summary>
public interface IPdfLayoutAnalyzer
{
    /// <summary>模型资产是否可用；false 时调用方按原文顺序继续，不做任何重排。</summary>
    bool IsAvailable { get; }

    /// <summary>分析整份 PDF；失败/未配置返回未应用结果，不抛业务异常。</summary>
    PdfLayoutAnalysisResult Analyze(ReadOnlyMemory<byte> content, CancellationToken ct = default);
}

/// <param name="Applied">是否实际执行了版面分析；false 表示降级（原文顺序保持）。</param>
/// <param name="Note">降级原因（资产缺失/模型加载失败等），供日志与诊断。</param>
public sealed record PdfLayoutAnalysisResult(bool Applied, string? Note = null);
