using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Documents.Excel;
using MudAdmin.Api.Contracts.Documents.Pdf;
using MudAdmin.Api.Contracts.Documents.Print;
using MudAdmin.Documents.Common;
using MudAdmin.Documents.Excel;
using MudAdmin.Documents.Extraction;
using MudAdmin.Documents.Extraction.Layout;
using MudAdmin.Documents.Generation;
using MudAdmin.Documents.Pdf;
using MudAdmin.Documents.Print;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Documents;

/// <summary>
/// 文档能力装配：Excel 导入/导出与 PDF 导出（NPOI / PDFsharp-MigraDoc）。
/// 新增 Word 等格式时在同一方法内按格式注册，不新建程序集。
/// </summary>
public static class DocumentsServiceCollectionExtensions
{
    public static IServiceCollection AddMudAdminDocuments(this IServiceCollection services, IConfiguration configuration)
    {
        // Excel 资源闸门（行数/体积上限，缺省即启用；配置节缺失时保持默认值）
        services.Configure<ExcelOptions>(configuration.GetSection(ExcelOptions.SectionName));
        // PDF 闸门与版面（PDFsharp 全量内存渲染，行数上限默认低于 Excel）
        services.Configure<PdfOptions>(configuration.GetSection(PdfOptions.SectionName));

        // 导出依赖 IDictService（Scoped，需读租户/请求上下文），故同为 Scoped；导入无状态，Singleton 即可
        services.AddScoped<IExcelExporter, ExcelExporter>();
        services.AddSingleton<IExcelImporter, ExcelImporter>();
        services.AddScoped<IPdfExporter, PdfExporter>();
        // 打印模板渲染（Word/HTML → PDF）：模块经 Contracts 端口调用，适配器不泄漏 NPOI/PDFsharp 类型
        services.AddSingleton<IDocumentRenderer, PrintDocumentRenderer>();
        // 导出文件名（展示时区时间戳）：模块控制器与宿主控制器共用
        services.AddScoped<IExportNaming, ExportNaming>();
        // 对话附件/知识索引/AI 文档读取共用的文本抽取（txt/docx/xlsx/pptx/pdf/图片 OCR）：
        // 无状态，限值随调用方传入；外层再包一层进程内抽取缓存（独立缓存容器，不污染全局 IMemoryCache）
        // PDF 整页渲染：文字转曲/位图不可解码时的兜底（PdfPig.Rendering.Skia），同时供视觉兜底复用
        services.AddSingleton<IDocumentPageRenderer, PdfPageRenderer>();
        // 页面归一化（方向/展平）：独立开关，与版面开关互不绑架；模型缺失只注记不阻断
        services.AddSingleton<IDocumentPageNormalizer, PageNormalizer>();
        // 版面/表格分析端口：模型随 SimdPaddleOCR 包内置；加载失败时自动降级为纯文本（不伪造结果）。
        services.AddSingleton<IDocumentLayoutAnalyzer, DocumentLayoutAnalyzer>();
        // 本地 OCR 引擎：懒加载模型；不可用时抽取链路不尝试识别、不消费预算
        services.AddSingleton<IDocumentOcrEngine, PaddleOcrEngine>();
        services.AddSingleton<DocumentTextExtractor>();
        services.AddSingleton<IDocumentTextExtractor>(provider =>
            new CachedDocumentTextExtractor(provider.GetRequiredService<DocumentTextExtractor>(),
                provider.GetRequiredService<IOptions<AiOptions>>()));
        // docx 生成（AI 受控生成专用）；xlsx 复用 IExcelExporter.ExportSheetsAsync
        services.AddSingleton<IDocumentDocxGenerator, OfficeDocumentDocxGenerator>();

        return services;
    }
}
