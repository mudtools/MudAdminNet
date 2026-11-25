namespace MudAdmin.Api.Contracts.Documents.Print;

/// <summary>打印模板引擎编码（与 flow_print_template.engine 取值一致）</summary>
public static class PrintTemplateEngine
{
    /// <summary>Word 模板（.docx，占位符 `${字段}`）</summary>
    public const string Word = "WORD";

    /// <summary>HTML 模板（.html/.htm，占位符 `${字段}`）</summary>
    public const string Html = "HTML";

    /// <summary>全部引擎</summary>
    public static readonly string[] All = [Word, Html];
}

/// <summary>打印模板保存与渲染共用的体积上限</summary>
public static class PrintTemplateLimits
{
    /// <summary>Word 模板字节上限</summary>
    public const long WordBytes = 10L * 1024 * 1024;

    /// <summary>HTML 模板字节上限</summary>
    public const long HtmlBytes = 2L * 1024 * 1024;

    /// <summary>按引擎取得模板字节上限</summary>
    public static long ForEngine(string? engine) =>
        string.Equals(engine?.Trim(), PrintTemplateEngine.Html, StringComparison.OrdinalIgnoreCase)
            ? HtmlBytes
            : WordBytes;

    /// <summary>字段映射 JSON 字节上限</summary>
    public const int MaxFieldMappingBytes = 256 * 1024;

    /// <summary>字段映射条目上限</summary>
    public const int MaxFieldMappings = 500;
}

/// <summary>打印映射数据路径的共享语法：点分字段与连续 [非负整数] 下标。</summary>
public static class PrintTemplatePath
{
    /// <summary>字段路径最大长度</summary>
    public const int MaxLength = 128;

    /// <summary>严格校验完整路径，拒绝空段、残缺下标和下标后的杂字符。</summary>
    public static bool IsValid(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Length > MaxLength)
        {
            return false;
        }
        foreach (var segment in path.Split('.'))
        {
            if (segment.Length == 0)
            {
                return false;
            }
            var bracket = segment.IndexOf('[');
            var name = bracket < 0 ? segment : segment[..bracket];
            if (name.Length > 0 && !name.All(character =>
                    char.IsAsciiLetterOrDigit(character) || character == '_'))
            {
                return false;
            }
            if (bracket < 0)
            {
                if (name.Length == 0)
                {
                    return false;
                }
                continue;
            }

            var remaining = segment.AsSpan(bracket);
            while (!remaining.IsEmpty)
            {
                if (remaining[0] != '[')
                {
                    return false;
                }
                var close = remaining.IndexOf(']');
                if (close <= 1)
                {
                    return false;
                }
                foreach (var digit in remaining[1..close])
                {
                    if (!char.IsAsciiDigit(digit))
                    {
                        return false;
                    }
                }
                remaining = remaining[(close + 1)..];
            }
        }
        return true;
    }
}

/// <summary>渲染输出格式</summary>
public static class DocumentOutputFormat
{
    /// <summary>PDF（默认，Word 模板经轻量版面转换）</summary>
    public const string Pdf = "PDF";

    /// <summary>DOCX（仅 WORD 引擎；返回占位符填充后的原模板）</summary>
    public const string Docx = "DOCX";
}

/// <summary>
/// 打印渲染请求：模板字节 + 占位符映射 + 单据数据。
/// <para>
/// <paramref name="FieldMapping"/> 的键是模板占位符名（不含 `${}` 定界符），值是数据路径
/// （点分路径，数组下标用 `[n]`，如 <c>items[0].name</c>）；数据路径缺失渲染为空串。
/// </para>
/// </summary>
public sealed record DocumentRenderRequest(
    string Engine,
    byte[] Template,
    IReadOnlyDictionary<string, string> FieldMapping,
    IReadOnlyDictionary<string, object?> Data,
    string? Title = null,
    string OutputFormat = DocumentOutputFormat.Pdf);

/// <summary>渲染结果（字节流 + 内容类型 + 建议文件名）</summary>
public sealed record DocumentRenderResult(byte[] Content, string ContentType, string FileName);

/// <summary>
/// 文档渲染端口（打印模板）：只暴露字节流，不泄漏 NPOI/PDFsharp 类型；
/// 实现见 <c>MudAdmin.Documents.Print.PrintDocumentRenderer</c>。
/// 非 Web 宿主未加载文档适配器时由基础设施层注册空实现（调用即提示未启用）。
/// </summary>
public interface IDocumentRenderer
{
    /// <summary>按模板与字段映射渲染文档</summary>
    Task<DocumentRenderResult> RenderAsync(DocumentRenderRequest request, CancellationToken ct = default);
}
