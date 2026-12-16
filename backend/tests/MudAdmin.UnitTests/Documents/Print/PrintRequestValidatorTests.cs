using MudAdmin.Api.Contracts.Documents.Print;
using MudAdmin.Documents.Print;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.UnitTests.Documents.Print;

public sealed class PrintRequestValidatorTests
{
    [Fact]
    public void 空模板应拒绝()
    {
        var error = Assert.Throws<ServiceException>(() =>
            PrintRequestValidator.Validate(Request(PrintTemplateEngine.Html, [])));
        Assert.Equal("打印模板内容为空，请重新上传模板", error.Message);
    }

    [Fact]
    public void 映射或数据为空应拒绝()
    {
        var error = Assert.Throws<ServiceException>(() =>
            PrintRequestValidator.Validate(Request(PrintTemplateEngine.Html, [1]) with { FieldMapping = null! }));
        Assert.Equal("打印字段映射和单据数据不能为空", error.Message);
    }

    [Fact]
    public void 不支持的引擎应拒绝()
    {
        var error = Assert.Throws<ServiceException>(() =>
            PrintRequestValidator.Validate(Request("PDF", [1])));
        Assert.Contains("不支持的打印引擎", error.Message);
    }

    [Fact]
    public void 引擎与输出格式应规范化大小写并去除空白()
    {
        var normalized = PrintRequestValidator.Validate(Request(" word ", [1]) with { OutputFormat = "docx" });

        Assert.Equal(PrintTemplateEngine.Word, normalized.Engine);
        Assert.Equal(DocumentOutputFormat.Docx, normalized.OutputFormat);
    }

    [Fact]
    public void 不支持的输出格式应拒绝()
    {
        var error = Assert.Throws<ServiceException>(() =>
            PrintRequestValidator.Validate(Request(PrintTemplateEngine.Html, [1]) with { OutputFormat = "PNG" }));
        Assert.Equal("不支持的输出格式", error.Message);
    }

    [Fact]
    public void HTML引擎不支持导出DOCX()
    {
        var error = Assert.Throws<ServiceException>(() =>
            PrintRequestValidator.Validate(Request(PrintTemplateEngine.Html, [1]) with
            {
                OutputFormat = DocumentOutputFormat.Docx,
            }));
        Assert.Equal("仅 Word 模板支持导出 DOCX", error.Message);
    }

    [Fact]
    public void HTML模板超过上限应拒绝()
    {
        var error = Assert.Throws<ServiceException>(() =>
            PrintRequestValidator.Validate(Request(PrintTemplateEngine.Html,
                new byte[PrintTemplateLimits.HtmlBytes + 1])));
        Assert.Contains("超过 2MB", error.Message);
    }

    [Fact]
    public void 字段映射条目过多应拒绝()
    {
        var mapping = Enumerable.Range(0, PrintTemplateLimits.MaxFieldMappings + 1)
            .ToDictionary(index => $"f{index}", index => "value");
        var error = Assert.Throws<ServiceException>(() =>
            PrintRequestValidator.Validate(Request(PrintTemplateEngine.Html, [1]) with { FieldMapping = mapping }));
        Assert.Contains("字段映射条目过多", error.Message);
    }

    private static DocumentRenderRequest Request(string engine, byte[] template)
        => new(engine, template, new Dictionary<string, string>(), new Dictionary<string, object?>());
}
