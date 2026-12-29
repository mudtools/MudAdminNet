using UglyToad.PdfPig;
using UglyToad.PdfPig.Rendering.Skia;

namespace MudAdmin.Documents.Extraction.Pdf;

/// <summary>
/// PDF 解析选项单一来源（文本遍与渲染遍共用）：<see cref="Options"/> 复用 <see cref="SkiaRenderingParsingOptions.Instance"/>，
/// 即“宽松解析 + 跳过缺失字体 + <c>SkiaRenderingFilterProvider</c>”；过滤器全部纯托管（JBIG2/JPX 为 C# 端口），无跨平台原生依赖。
/// 不用 PdfPig 缺省过滤器：<c>DefaultFilterProvider</c> 的 JBIG2 是空实现，黑白扫描件 JBIG2 位图解不出像素、<c>TryGetPng</c> 失败；
/// <c>SkiaRenderingFilterProvider</c> 用 PdfboxJbig2 端口替换 JBIG2，DCT/JPX 也走纯托管端口——这是“内嵌位图 OCR”真正生效的前提。
/// </summary>
internal static class PdfParsingOptions
{
    /// <summary>文本遍与渲染遍共用的解析选项（同一份文件两遍结论一致）。</summary>
    internal static ParsingOptions Options => SkiaRenderingParsingOptions.Instance;
}
