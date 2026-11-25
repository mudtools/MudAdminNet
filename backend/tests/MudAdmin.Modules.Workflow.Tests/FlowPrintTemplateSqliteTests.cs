using System.Globalization;
using System.Text;

using FreeSql;
using Microsoft.Extensions.Options;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Documents.Print;
using MudAdmin.Documents.Print;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.Modules.Workflow.Persistence;
using MudAdmin.Modules.Workflow.ReadModels;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

using NPOI.XWPF.UserModel;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>
/// P8 打印模板（Sqlite 临时库 + 真实仓储/渲染器 + 假存储端口）：
/// 表结构、表单版本绑定、名称唯一、模板文件校验，以及 Word/HTML 两条渲染链路。
/// </summary>
public sealed class FlowPrintTemplateSqliteTests : IAsyncLifetime
{
    private const long FormId = 9001;
    private const long VersionId = 7001;
    private const long TemplateOssId = 42;
    private const long DataId = 5001;

    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_wf_print_{Guid.NewGuid():N}.db");
    private IFreeSql _fsql = null!;
    private FlowPrintTemplateRepository _repository = null!;
    private readonly FakeStoredFileReader _files = new();
    private PrintDocumentRenderer _renderer = null!;

    public async Task InitializeAsync()
    {
        _fsql = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
            .Build();
        new WorkflowEntityMappings().Configure(_fsql);
        _fsql.CodeFirst.SyncStructure<FlowPrintTemplate>();
        _fsql.CodeFirst.SyncStructure<FlowForm>();
        _fsql.CodeFirst.SyncStructure<FlowFormVersionRecord>();
        _fsql.CodeFirst.SyncStructure<FlowFormData>();
        _repository = new FlowPrintTemplateRepository(_fsql);
        _renderer = new PrintDocumentRenderer(Options.Create(new PdfOptions()), TimeProvider.System);

        await _fsql.Insert(new FlowForm
        {
            Id = FormId,
            FormCode = "leave",
            FormName = "请假表单",
            FormType = FlowForm.TypeInternal,
            IsPublish = FlowForm.Published,
            CurrentVersionId = VersionId
        }).ExecuteAffrowsAsync();
        await _fsql.Insert(new FlowFormVersionRecord
        {
            Id = VersionId,
            FormId = FormId,
            Version = 1,
            IsPublish = FlowFormVersionRecord.Published,
            FormContent = "{\"schemaVersion\":1,\"engine\":\"form-create\",\"rule\":[]}"
        }).ExecuteAffrowsAsync();
    }

    public Task DisposeAsync()
    {
        _fsql.Dispose();
        if (File.Exists(_dbPath))
        {
            File.Delete(_dbPath);
        }
        return Task.CompletedTask;
    }

    private static FlowPrintTemplateBo NewBody(string name = "请假单打印", string engine = PrintTemplateEngine.Word,
        long templateOssId = TemplateOssId) => new()
    {
        Name = name,
        FormId = FormId,
        FormVersionId = VersionId,
        Engine = engine,
        TemplateOssId = templateOssId,
        FieldMapping = "{\"applicant\":\"applicant\",\"days\":\"leaveDays\"}",
        Enabled = 1
    };

    private static byte[] BuildDocx(string text)
    {
        using var stream = new MemoryStream();
        using (var document = new XWPFDocument())
        {
            var paragraph = document.CreateParagraph();
            paragraph.CreateRun().SetText(text);
            document.Write(stream);
        }
        return stream.ToArray();
    }

    private static string ReadDocxText(byte[] content)
    {
        using var stream = new MemoryStream(content, writable: false);
        using var document = new XWPFDocument(stream);
        return string.Join("\n", document.Paragraphs.Select(paragraph => paragraph.Text));
    }

    [Fact]
    public void 表结构_按映射建表且字段映射列存在()
    {
        var columns = Convert.ToInt32(_fsql.Ado.ExecuteScalar(
            "SELECT COUNT(1) FROM pragma_table_info('flow_print_template') WHERE name IN " +
            "('name','form_id','form_version_id','engine','template_oss_id','field_mapping','enabled')"),
            CultureInfo.InvariantCulture);
        Assert.Equal(7, columns);
    }

    [Fact]
    public async Task 新增_校验表单版本与模板文件并落库()
    {
        _files.Put(TemplateOssId, BuildDocx("申请人：${applicant}，请假 ${days} 天"), "leave.docx");
        var handler = new AddFlowPrintTemplateCommandHandler(_repository, _files);

        var id = await handler.Handle(new AddFlowPrintTemplateCommand(NewBody()), CancellationToken.None);

        var saved = await _repository.GetAsync(id);
        Assert.NotNull(saved);
        Assert.Equal("请假单打印", saved!.Name);
        Assert.Equal(1, saved.Enabled);
    }

    [Fact]
    public async Task 新增_版本不属于表单时拒绝()
    {
        _files.Put(TemplateOssId, BuildDocx("模板"), "leave.docx");
        var handler = new AddFlowPrintTemplateCommandHandler(_repository, _files);
        var body = NewBody();
        body.FormVersionId = 9999;

        await Assert.ThrowsAsync<ServiceException>(() =>
            handler.Handle(new AddFlowPrintTemplateCommand(body), CancellationToken.None).AsTask());
    }

    [Fact]
    public async Task 新增_同一表单版本下名称重复时拒绝()
    {
        _files.Put(TemplateOssId, BuildDocx("模板"), "leave.docx");
        var handler = new AddFlowPrintTemplateCommandHandler(_repository, _files);
        await handler.Handle(new AddFlowPrintTemplateCommand(NewBody()), CancellationToken.None);

        await Assert.ThrowsAsync<ServiceException>(() =>
            handler.Handle(new AddFlowPrintTemplateCommand(NewBody()), CancellationToken.None).AsTask());
    }

    [Fact]
    public async Task 新增_Word模板必须是docx()
    {
        _files.Put(TemplateOssId, Encoding.UTF8.GetBytes("<p>模板</p>"), "leave.html");
        var handler = new AddFlowPrintTemplateCommandHandler(_repository, _files);

        await Assert.ThrowsAsync<ServiceException>(() =>
            handler.Handle(new AddFlowPrintTemplateCommand(NewBody()), CancellationToken.None).AsTask());
    }

    [Fact]
    public async Task 渲染_Word模板填充占位符导出DOCX()
    {
        _files.Put(TemplateOssId, BuildDocx("申请人：${applicant}，请假 ${days} 天"), "leave.docx");
        var id = await new AddFlowPrintTemplateCommandHandler(_repository, _files)
            .Handle(new AddFlowPrintTemplateCommand(NewBody()), CancellationToken.None);
        await SeedFormDataAsync();

        var handler = new RenderFlowPrintTemplateQueryHandler(_repository, _files, _renderer);
        var result = await handler.Handle(new RenderFlowPrintTemplateQuery(id, new FlowPrintRenderBo
        {
            DataId = DataId,
            OutputFormat = DocumentOutputFormat.Docx
        }), CancellationToken.None);

        Assert.Equal("application/vnd.openxmlformats-officedocument.wordprocessingml.document",
            result.ContentType);
        var text = ReadDocxText(result.Content);
        Assert.Contains("张三", text);
        Assert.Contains("3 天", text);
        Assert.DoesNotContain("${applicant}", text);
    }

    [Fact]
    public async Task 渲染_HTML模板输出PDF()
    {
        _files.Put(TemplateOssId, Encoding.UTF8.GetBytes(
            "<h1>请假单</h1><p>申请人：${applicant}</p><p>天数：${days}</p>"), "leave.html");
        var id = await new AddFlowPrintTemplateCommandHandler(_repository, _files)
            .Handle(new AddFlowPrintTemplateCommand(NewBody(engine: PrintTemplateEngine.Html)), CancellationToken.None);
        await SeedFormDataAsync();

        var handler = new RenderFlowPrintTemplateQueryHandler(_repository, _files, _renderer);
        var result = await handler.Handle(new RenderFlowPrintTemplateQuery(id, new FlowPrintRenderBo
        {
            DataId = DataId
        }), CancellationToken.None);

        Assert.Equal("application/pdf", result.ContentType);
        Assert.True(result.Content.Length > 4);
        Assert.Equal("%PDF"u8.ToArray(), result.Content[..4]);
    }

    [Fact]
    public async Task 渲染_单据表单与模板不一致时拒绝()
    {
        _files.Put(TemplateOssId, BuildDocx("申请人 ${applicant}"), "leave.docx");
        var id = await new AddFlowPrintTemplateCommandHandler(_repository, _files)
            .Handle(new AddFlowPrintTemplateCommand(NewBody()), CancellationToken.None);
        await _fsql.Insert(new FlowFormData
        {
            Id = DataId,
            FormId = 123456,
            FormVersionId = VersionId,
            DefinitionId = 1,
            InstanceId = 1,
            BusinessId = "other-1"
        }).ExecuteAffrowsAsync();

        var handler = new RenderFlowPrintTemplateQueryHandler(_repository, _files, _renderer);
        await Assert.ThrowsAsync<ServiceException>(() => handler.Handle(
            new RenderFlowPrintTemplateQuery(id, new FlowPrintRenderBo { DataId = DataId }),
            CancellationToken.None).AsTask());
    }

    private async Task SeedFormDataAsync()
    {
        await _fsql.Insert(new FlowFormData
        {
            Id = DataId,
            FormId = FormId,
            FormVersionId = VersionId,
            DefinitionId = 1,
            InstanceId = 1,
            BusinessId = "leave-1",
            BusinessTitle = "张三的请假单",
            Data = "{\"applicant\":\"张三\",\"leaveDays\":3}"
        }).ExecuteAffrowsAsync();
    }

    private sealed class FakeStoredFileReader : IStoredFileReader
    {
        private readonly Dictionary<long, StoredFileContent> _files = [];

        public void Put(long ossId, byte[] content, string fileName)
            => _files[ossId] = new StoredFileContent(content, null, fileName);

        public Task<StoredFileContent?> ReadAsync(long ossId, CancellationToken ct = default)
            => Task.FromResult(_files.TryGetValue(ossId, out var file) ? file : null);
    }
}
