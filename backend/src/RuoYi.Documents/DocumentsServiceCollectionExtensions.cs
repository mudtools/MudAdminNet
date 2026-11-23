using RuoYi.Api.Contracts.Documents;
using RuoYi.Api.Contracts.Documents.Excel;
using RuoYi.Api.Contracts.Documents.Pdf;
using RuoYi.Documents.Common;
using RuoYi.Documents.Excel;
using RuoYi.Documents.Pdf;
using RuoYi.SharedKernel.Options;

namespace RuoYi.Documents;

/// <summary>
/// 文档能力装配：Excel 导入/导出与 PDF 导出（NPOI / PDFsharp-MigraDoc）。
/// 新增 Word 等格式时在同一方法内按格式注册，不新建程序集。
/// </summary>
public static class DocumentsServiceCollectionExtensions
{
    public static IServiceCollection AddRuoYiDocuments(this IServiceCollection services, IConfiguration configuration)
    {
        // Excel 资源闸门（行数/体积上限，缺省即启用；配置节缺失时保持默认值）
        services.Configure<ExcelOptions>(configuration.GetSection(ExcelOptions.SectionName));
        // PDF 闸门与版面（PDFsharp 全量内存渲染，行数上限默认低于 Excel）
        services.Configure<PdfOptions>(configuration.GetSection(PdfOptions.SectionName));

        // 导出依赖 IDictService（Scoped，需读租户/请求上下文），故同为 Scoped；导入无状态，Singleton 即可
        services.AddScoped<IExcelExporter, ExcelExporter>();
        services.AddSingleton<IExcelImporter, ExcelImporter>();
        services.AddScoped<IPdfExporter, PdfExporter>();
        // 导出文件名（展示时区时间戳）：模块控制器与宿主控制器共用
        services.AddScoped<IExportNaming, ExportNaming>();

        return services;
    }
}
