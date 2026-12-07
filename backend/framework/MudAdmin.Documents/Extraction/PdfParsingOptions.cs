using UglyToad.PdfPig;
using UglyToad.PdfPig.Rendering.Skia;

namespace MudAdmin.Documents.Extraction;

/// <summary>
/// PDF 解析选项单一来源（文本遍与渲染遍共用）：
/// <see cref="Options"/> 直接复用 <see cref="SkiaRenderingParsingOptions.Instance"/>，
/// 即“宽松解析 + 跳过缺失字体 + <c>SkiaRenderingFilterProvider</c>”。
/// <para>
/// <b>为什么不用 PdfPig 缺省过滤器</b>：缺省 <c>DefaultFilterProvider</c> 的 JBIG2 过滤器是空实现，
/// 黑白扫描件（大量公文/合同扫描）内嵌的 JBIG2 位图解码不出像素，<c>TryGetPng</c> 直接失败；
/// <c>SkiaRenderingFilterProvider</c> 用 PdfboxJbig2 端口替换了 JBIG2，并把 DCT（JPEG）解码成原始像素、
/// JPX（JPEG2000）也走纯托管端口——这正是“内嵌位图 OCR”这一级能真正生效的前提。
/// </para>
/// <para>
/// 该提供者的过滤器集合全部为纯托管实现（JBIG2 / JPX 均为 C# 端口，无原生库），
/// 与 <c>PdfPig.Rendering.Skia</c> 同版本发布，不存在跨平台原生依赖风险。
/// </para>
/// </summary>
internal static class PdfParsingOptions
{
    /// <summary>文本遍与渲染遍共用的解析选项（同一份文件两遍结论一致）。</summary>
    internal static ParsingOptions Options => SkiaRenderingParsingOptions.Instance;
}
