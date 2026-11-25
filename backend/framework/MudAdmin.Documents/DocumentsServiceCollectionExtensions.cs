using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Documents.Excel;
using MudAdmin.Api.Contracts.Documents.Pdf;
using MudAdmin.Api.Contracts.Documents.Print;
using MudAdmin.Documents.Common;
using MudAdmin.Documents.Excel;
using MudAdmin.Documents.Extraction;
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
        // 对话附件文本抽取（txt/docx/xlsx/pdf）：无状态，限值随 AiOptions.Attachment
        services.AddSingleton<IDocumentTextExtractor, DocumentTextExtractor>();

        return services;
    }
}
