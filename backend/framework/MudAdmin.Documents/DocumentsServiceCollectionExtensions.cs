using System.Net;
using System.Net.Http;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Documents.Excel;
using MudAdmin.Api.Contracts.Documents.Pdf;
using MudAdmin.Api.Contracts.Documents.Print;
using MudAdmin.Documents.Common;
using MudAdmin.Documents.Excel;
using MudAdmin.Documents.Extraction;
using MudAdmin.Documents.Extraction.Formats;
using MudAdmin.Documents.Extraction.Layout;
using MudAdmin.Documents.Extraction.Pdf;
using MudAdmin.Documents.Extraction.Regions;
using MudAdmin.Documents.Generation;
using MudAdmin.Documents.Parsing.External;
using MudAdmin.Documents.Parsing.Media;
using MudAdmin.Documents.Pdf;
using MudAdmin.Documents.Print;
using MudAdmin.Infrastructure.Abstractions.Http;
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

        // 真实实现覆盖执行端组合根的 Null 兜底：RemoveAll 保证只剩一个有效描述符，不依赖注册顺序
        // 导出依赖 IDictService（Scoped，需读租户/请求上下文），禁止改为 Singleton
        services.RemoveAll<IExcelExporter>();
        services.AddScoped<IExcelExporter, ExcelExporter>();
        services.RemoveAll<IExcelImporter>();
        services.AddSingleton<IExcelImporter, ExcelImporter>();
        services.AddScoped<IPdfExporter, PdfExporter>();
        // 打印模板渲染（Word/HTML → PDF）：模块经 Contracts 端口调用，适配器不泄漏 NPOI/PDFsharp 类型
        services.AddSingleton<PrintPdfDocumentWriter>();
        services.AddSingleton<WordPdfLayoutConverter>();
        services.AddSingleton<WordPrintRenderer>();
        services.AddSingleton<HtmlPrintRenderer>();
        services.AddSingleton(provider => new PrintDocumentRenderer(
            provider.GetRequiredService<WordPrintRenderer>(),
            provider.GetRequiredService<HtmlPrintRenderer>(),
            provider.GetRequiredService<TimeProvider>()));
        services.RemoveAll<IDocumentRenderer>();
        services.AddSingleton<IDocumentRenderer>(provider => provider.GetRequiredService<PrintDocumentRenderer>());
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
        // 抽取链路阶段协作者：无状态，全部 Singleton；区域语义描述器是 Scoped，经适配器按页开作用域
        services.AddSingleton<IPdfRegionDescriber, DocumentRegionDescriberAdapter>();
        services.AddSingleton<PdfLayoutTablePipeline>();
        services.AddSingleton<PdfOcrLadder>();
        services.AddSingleton<PdfSealRecognizer>();
        services.AddSingleton<PdfRegionSemanticDescriber>();
        services.AddSingleton<PdfPageProcessor>();
        // 各格式抽取器按扩展名注册，注册表在重复扩展名或空集合时启动期直接失败
        services.AddSingleton<IDocumentFormatExtractor, PlainTextFormatExtractor>();
        // html/jsonl 属文本族，紧跟纯文本；jsonl 字段口径取 Ai:Rag:JsonlFieldWhitelist
        services.AddSingleton<IDocumentFormatExtractor, HtmlFormatExtractor>();
        services.AddSingleton<IDocumentFormatExtractor, JsonlFormatExtractor>();
        services.AddSingleton<IDocumentFormatExtractor, WordFormatExtractor>();
        services.AddSingleton<IDocumentFormatExtractor, ExcelFormatExtractor>();
        services.AddSingleton<IDocumentFormatExtractor, PowerPointFormatExtractor>();
        // 邮件（.eml/.msg）与 EPUB 复用同一抽取门面：附件进 Attachments，由索引准备阶段消费
        services.AddSingleton<IDocumentFormatExtractor, EmailFormatExtractor>();
        services.AddSingleton<IDocumentFormatExtractor, EpubFormatExtractor>();
        // Pdf 注册在图片之前：SupportedExtensions 顺序须与重构前一致（pdf 与办公文档相邻）
        services.AddSingleton<IDocumentFormatExtractor, PdfFormatExtractor>();
        services.AddSingleton<IDocumentFormatExtractor, ImageFormatExtractor>();
        services.AddSingleton<DocumentFormatExtractorRegistry>();
        services.AddSingleton<DocumentExtractionDispatcher>();
        services.AddSingleton(provider => new DocumentTextExtractor(
            provider.GetRequiredService<DocumentExtractionDispatcher>(),
            provider.GetRequiredService<IOptions<AiOptions>>()));
        services.RemoveAll<IDocumentTextExtractor>();
        services.AddSingleton<IDocumentTextExtractor>(provider =>
            new CachedDocumentTextExtractor(provider.GetRequiredService<DocumentTextExtractor>(),
                provider.GetRequiredService<IOptions<AiOptions>>()));
        // docx 生成（AI 受控生成专用）；xlsx 复用 IExcelExporter.ExportSheetsAsync
        services.RemoveAll<IDocumentDocxGenerator>();
        services.AddSingleton<IDocumentDocxGenerator, OfficeDocumentDocxGenerator>();

        return services;
    }

    /// <summary>
    /// 外部文档解析器（MinerU/Docling）装配：仅 Web 宿主与 AiWorker 调用，
    /// 其它执行端未装配即按本地档降级。URL/令牌来自 <c>Ai:Rag:ExternalParser:*</c> 部署注入，
    /// 出站策略走 <c>Outbound:AiParser</c>（内网友好，不做公网地址校验）。
    /// <para>
    /// <paramref name="usageHandlerFactory"/> 用于注入成本归因转发（宿主把事件写入 <c>sys_ai_usage</c>）：
    /// 适配器不依赖用量端口，组合根在解析期从容器取出真实记录器。
    /// </para>
    /// <para>
    /// 必须按 Scoped 注册：工厂在解析期经 <paramref name="usageHandlerFactory"/> 读取 Scoped 的
    /// <c>IAiUsageRecorder</c>，若注册为 Singleton，工厂捕获根容器后解析该服务会被 DI 拒绝。
    /// </para>
    /// </summary>
    public static IServiceCollection AddMudAdminExternalDocumentParsers(this IServiceCollection services,
        Func<IServiceProvider, ExternalDocumentParseUsageHandler?>? usageHandlerFactory = null)
    {
        services.RemoveAll<IExternalDocumentParser>();
        services.AddScoped<IExternalDocumentParser>(provider => new ExternalDocumentParser(
            provider.GetRequiredService<IOutboundHttpClient>(),
            provider.GetRequiredService<IOptionsMonitor<AiOptions>>(),
            provider.GetRequiredService<IOptionsMonitor<OutboundPolicyOptions>>(),
            provider.GetRequiredService<ILogger<ExternalDocumentParser>>(),
            usageHandlerFactory?.Invoke(provider)));
        return services;
    }

    /// <summary>
    /// 多模态引用抽取装配：仅宿主已注册 <c>IKnowledgeFileWriter</c> 时可用，
    /// 未装配的执行端保留模块内 Null 兜底（不生成媒体引用，索引不受影响）。
    /// <para>
    /// 必须按 Scoped 注册：<see cref="MediaRefExtractor"/> 依赖 Scoped 的
    /// <c>IKnowledgeFileWriter</c>（内部再依赖当前用户/租户上下文），若注册为 Singleton，
    /// 工厂捕获根容器后解析 Scoped 服务会被 DI 拒绝。
    /// </para>
    /// </summary>
    public static IServiceCollection AddMudAdminMediaRefs(this IServiceCollection services)
    {
        services.RemoveAll<IMediaRefExtractor>();
        services.AddScoped<IMediaRefExtractor>(provider => new MediaRefExtractor(
            provider.GetRequiredService<IKnowledgeFileWriter>(),
            provider.GetRequiredService<ILogger<MediaRefExtractor>>()));
        return services;
    }
}
