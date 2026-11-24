using System.Text.Json;
using System.Text.RegularExpressions;

namespace MudAdmin.Modules.Workflow.Domain;

/// <summary>
/// 打印模板（flow_print_template）：绑定表单版本，模板文件存对象存储（sys_oss），
/// 占位符 `${字段}` 经字段映射从单据数据取值，渲染走 <c>IDocumentRenderer</c>。
/// 表由 FreeSql CodeFirst 按显式映射自动同步创建。
/// </summary>
public class FlowPrintTemplate : LogicalDeleteEntity, IAggregateRoot
{
    /// <summary>主键id</summary>
    public long Id { get; set; }

    /// <summary>模板名称（同一表单版本内唯一）</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>表单表头id（flow_form.id）</summary>
    public long FormId { get; set; }

    /// <summary>绑定的表单版本（flow_form_version.id，字段映射按该版本设计）</summary>
    public long FormVersionId { get; set; }

    /// <summary>模板引擎（WORD/HTML，见 <c>PrintTemplateEngine</c>）</summary>
    public string Engine { get; set; } = string.Empty;

    /// <summary>模板文件（sys_oss.id）</summary>
    public long TemplateOssId { get; set; }

    /// <summary>字段映射（JSON 对象：占位符名 → 数据路径，路径支持点分与 [n] 下标）</summary>
    public string FieldMapping { get; set; } = "{}";

    /// <summary>是否启用（0停用 1启用）</summary>
    public int Enabled { get; set; } = 1;

    /// <summary>备注</summary>
    public string? Remark { get; set; }
}

/// <summary>打印模板规则：名称/引擎/文件/字段映射的形状校验（文件内容校验由应用层经存储端口完成）</summary>
public static class FlowPrintTemplateRules
{
    /// <summary>占位符与数据路径合法字符（与渲染器占位符正则一致）</summary>
    private static readonly Regex TokenPattern = new("^[A-Za-z0-9_.\\[\\]]{1,128}$", RegexOptions.Compiled);

    /// <summary>Word 模板扩展名</summary>
    private static readonly string[] WordExtensions = [".docx"];

    /// <summary>HTML 模板扩展名</summary>
    private static readonly string[] HtmlExtensions = [".html", ".htm"];

    /// <summary>Word 模板体积上限</summary>
    public const long MaxWordBytes = 20 * 1024 * 1024;

    /// <summary>HTML 模板体积上限</summary>
    public const long MaxHtmlBytes = 2 * 1024 * 1024;

    /// <summary>校验实体，失败抛业务异常（中文文案）</summary>
    public static void EnsureValid(FlowPrintTemplate entity)
    {
        var name = entity.Name?.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ServiceException("模板名称不能为空");
        }
        if (name.Length > 100)
        {
            throw new ServiceException("模板名称长度不能超过100个字符");
        }
        if (entity.FormId <= 0 || entity.FormVersionId <= 0)
        {
            throw new ServiceException("打印模板必须绑定表单版本");
        }
        if (!MudAdmin.Api.Contracts.Documents.Print.PrintTemplateEngine.All.Contains(entity.Engine))
        {
            throw new ServiceException("不支持的模板引擎");
        }
        if (entity.TemplateOssId <= 0)
        {
            throw new ServiceException("模板文件不能为空");
        }
        if (entity.Enabled is not (0 or 1))
        {
            throw new ServiceException("启用状态只能是 0 或 1");
        }
        ValidateMapping(entity.FieldMapping);
    }

    /// <summary>字段映射必须是 JSON 对象，键/值均为合法占位符或数据路径</summary>
    public static void ValidateMapping(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new ServiceException("字段映射不能为空");
        }
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException error)
        {
            throw new ServiceException($"字段映射不是合法 JSON：{error.Message}");
        }

        using (document)
        {
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                throw new ServiceException("字段映射必须是 JSON 对象");
            }
            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (!TokenPattern.IsMatch(property.Name))
                {
                    throw new ServiceException($"字段映射的占位符[{property.Name}]非法");
                }
                if (property.Value.ValueKind == JsonValueKind.String
                    && !TokenPattern.IsMatch(property.Value.GetString()!))
                {
                    throw new ServiceException($"字段映射[{property.Name}]的数据路径非法");
                }
                if (property.Value.ValueKind != JsonValueKind.String)
                {
                    throw new ServiceException($"字段映射[{property.Name}]的数据路径必须是字符串");
                }
            }
        }
    }

    /// <summary>模板文件扩展名是否与引擎匹配（文件中缺失名称时不做判断）</summary>
    public static void EnsureFileMatchesEngine(string engine, string? fileName, long length)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return;
        }
        var extension = Path.GetExtension(fileName).ToLowerInvariant();
        var allowed = engine == MudAdmin.Api.Contracts.Documents.Print.PrintTemplateEngine.Word
            ? WordExtensions
            : HtmlExtensions;
        if (!allowed.Contains(extension))
        {
            throw new ServiceException(engine == MudAdmin.Api.Contracts.Documents.Print.PrintTemplateEngine.Word
                ? "Word 模板文件必须是 .docx"
                : "HTML 模板文件必须是 .html 或 .htm");
        }
        var limit = engine == MudAdmin.Api.Contracts.Documents.Print.PrintTemplateEngine.Word
            ? MaxWordBytes
            : MaxHtmlBytes;
        if (length > limit)
        {
            throw new ServiceException($"模板文件超过 {limit / 1024 / 1024}MB 限制");
        }
    }
}
