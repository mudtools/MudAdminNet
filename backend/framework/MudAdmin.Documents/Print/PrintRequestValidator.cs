using MudAdmin.Api.Contracts.Documents.Print;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Documents.Print;

/// <summary>打印渲染请求校验：引擎/输出格式/模板体积/字段映射条目数，返回规范化后的请求。</summary>
internal static class PrintRequestValidator
{
    public static DocumentRenderRequest Validate(DocumentRenderRequest request)
    {
        if (request.Template is null || request.Template.Length == 0)
        {
            throw new ServiceException("打印模板内容为空，请重新上传模板");
        }
        if (request.FieldMapping is null || request.Data is null)
        {
            throw new ServiceException("打印字段映射和单据数据不能为空");
        }
        var engine = request.Engine?.Trim().ToUpperInvariant();
        if (engine is not (PrintTemplateEngine.Word or PrintTemplateEngine.Html))
        {
            throw new ServiceException($"不支持的打印引擎[{request.Engine}]，仅允许 WORD/HTML");
        }
        var outputFormat = request.OutputFormat?.Trim().ToUpperInvariant() ?? DocumentOutputFormat.Pdf;
        if (outputFormat is not (DocumentOutputFormat.Pdf or DocumentOutputFormat.Docx))
        {
            throw new ServiceException("不支持的输出格式");
        }
        if (outputFormat == DocumentOutputFormat.Docx && engine != PrintTemplateEngine.Word)
        {
            throw new ServiceException("仅 Word 模板支持导出 DOCX");
        }

        var normalized = request with { Engine = engine, OutputFormat = outputFormat };
        var maxTemplateBytes = PrintTemplateLimits.ForEngine(engine);
        if (normalized.Template.Length > maxTemplateBytes)
        {
            throw new ServiceException($"打印模板超过 {maxTemplateBytes / 1024 / 1024}MB，无法渲染");
        }
        if (normalized.FieldMapping.Count > PrintTemplateLimits.MaxFieldMappings)
        {
            throw new ServiceException("字段映射条目过多（上限 500），请精简后重试");
        }
        return normalized;
    }
}
