using RuoYi.Api.Contracts.Excel;
using RuoYi.Documents.Excel;
using RuoYi.SharedKernel.Options;

namespace RuoYi.Documents;

/// <summary>
/// 文档能力装配：当前提供 Excel 导出/导入与导出文件名（NPOI）。
/// 新增 Word/PDF 时在同一方法内按格式注册，不新建程序集。
/// </summary>
public static class DocumentsServiceCollectionExtensions
{
    public static IServiceCollection AddRuoYiDocuments(this IServiceCollection services, IConfiguration configuration)
    {
        // Excel 资源闸门（行数/体积上限，缺省即启用；配置节缺失时保持默认值）
        services.Configure<ExcelOptions>(configuration.GetSection(ExcelOptions.SectionName));

        // 导出依赖 IDictService（Scoped，需读租户/请求上下文），故同为 Scoped；导入无状态，Singleton 即可
        services.AddScoped<IExcelExporter, ExcelExporter>();
        services.AddSingleton<IExcelImporter, ExcelImporter>();
        // 导出文件名（展示时区时间戳）：模块控制器与宿主控制器共用
        services.AddScoped<IExcelExportNaming, ExcelExportNaming>();

        return services;
    }
}
