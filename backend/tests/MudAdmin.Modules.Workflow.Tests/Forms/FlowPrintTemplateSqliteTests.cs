using FreeSql;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Documents.Print;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Documents;
using MudAdmin.Modules.Workflow.Application.Forms;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.Modules.Workflow.Persistence;
using MudAdmin.Modules.Workflow.ReadModels;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;
using NPOI.XWPF.UserModel;
using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>
/// 打印模板（Sqlite 临时库 + 真实仓储/渲染器 + 假存储端口）：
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
    private ServiceProvider? _provider;
    private IDocumentRenderer _renderer = null!;
    private readonly FakeCurrentUser _currentUser = new();
    private readonly IDataScopeService _dataScope = new FakeDataScope();

    private RenderFlowPrintTemplateQueryHandler RenderHandler()
        => new(_repository, _files, _renderer, _fsql, _currentUser, _dataScope);

private static readonly Task<string> SchemaTemplateTask =
SqliteSchemaTemplate.GetAsync(
"flow_print_template",
async fsql =>
{
new WorkflowEntityMappings().Apply(fsql);
fsql.CodeFirst.SyncStructure<FlowPrintTemplate>();
fsql.CodeFirst.SyncStructure<FlowForm>();
fsql.CodeFirst.SyncStructure<FlowFormVersionRecord>();
fsql.CodeFirst.SyncStructure<FlowFormData>();
fsql.CodeFirst.SyncStructure<FlowInstance>();
fsql.CodeFirst.SyncStructure<FlowTask>();
fsql.CodeFirst.SyncStructure<FlowHisTask>();
fsql.CodeFirst.SyncStructure<FlowTaskUser>();
fsql.CodeFirst.SyncStructure<FlowCc>();
});

public async Task InitializeAsync()
{
File.Copy(await SchemaTemplateTask, _dbPath, overwrite: true);
_fsql = new FreeSqlBuilder()
.UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
.Build();
new WorkflowEntityMappings().Apply(_fsql);
        _repository = new FlowPrintTemplateRepository(_fsql);
        var services = new ServiceCollection();
        services.AddSingleton(TimeProvider.System);
        services.AddMudAdminDocuments(new ConfigurationBuilder().Build());
        _provider = services.BuildServiceProvider();
        _renderer = _provider.GetRequiredService<IDocumentRenderer>();
        _currentUser.LoginUser = User(100, "1");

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
        _provider?.Dispose();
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

        var handler = RenderHandler();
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
    public async Task 渲染_Word模板输出PDF()
    {
        _files.Put(TemplateOssId, BuildDocx("申请人：${applicant}，请假 ${days} 天"), "leave.docx");
        var id = await new AddFlowPrintTemplateCommandHandler(_repository, _files)
            .Handle(new AddFlowPrintTemplateCommand(NewBody()), CancellationToken.None);
        await SeedFormDataAsync();

        var handler = RenderHandler();
        var result = await handler.Handle(new RenderFlowPrintTemplateQuery(id, new FlowPrintRenderBo
        {
            DataId = DataId
        }), CancellationToken.None);

        Assert.Equal("application/pdf", result.ContentType);
        Assert.True(result.Content.Length > 4);
        Assert.Equal("%PDF"u8.ToArray(), result.Content[..4]);
    }

    [Fact]
    public async Task 渲染_HTML模板输出PDF()
    {
        _files.Put(TemplateOssId, Encoding.UTF8.GetBytes(
            "<h1>请假单</h1><p>申请人：${applicant}</p><p>天数：${days}</p>"), "leave.html");
        var id = await new AddFlowPrintTemplateCommandHandler(_repository, _files)
            .Handle(new AddFlowPrintTemplateCommand(NewBody(engine: PrintTemplateEngine.Html)), CancellationToken.None);
        await SeedFormDataAsync();

        var handler = RenderHandler();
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
            BusinessId = "other-1",
            CreateBy = 100,
            CreateDept = 10
        }).ExecuteAffrowsAsync();
        await SeedInstanceAsync(FormId);

        var handler = RenderHandler();
        await Assert.ThrowsAsync<ServiceException>(() => handler.Handle(
            new RenderFlowPrintTemplateQuery(id, new FlowPrintRenderBo { DataId = DataId }),
            CancellationToken.None).AsTask());
    }

    [Fact]
    public async Task 渲染_非实例参与人拒绝且不读取模板()
    {
        _files.Put(TemplateOssId, BuildDocx("模板"), "leave.docx");
        var id = await new AddFlowPrintTemplateCommandHandler(_repository, _files)
            .Handle(new AddFlowPrintTemplateCommand(NewBody()), CancellationToken.None);
        await SeedFormDataAsync();
        _currentUser.LoginUser = User(300, "1");
        var readCount = _files.ReadCount;

        var error = await Assert.ThrowsAsync<DomainException>(() => RenderHandler().Handle(
            new RenderFlowPrintTemplateQuery(id, new FlowPrintRenderBo { DataId = DataId }),
            CancellationToken.None).AsTask());

        Assert.Contains("无权查看", error.Message);
        Assert.Equal(readCount, _files.ReadCount);
    }

    [Fact]
    public async Task 渲染_数据范围不可见等价单据不存在()
    {
        _files.Put(TemplateOssId, BuildDocx("模板"), "leave.docx");
        var id = await new AddFlowPrintTemplateCommandHandler(_repository, _files)
            .Handle(new AddFlowPrintTemplateCommand(NewBody()), CancellationToken.None);
        await SeedFormDataAsync();
        _currentUser.LoginUser = User(300, "5");
        var readCount = _files.ReadCount;

        var error = await Assert.ThrowsAsync<DomainException>(() => RenderHandler().Handle(
            new RenderFlowPrintTemplateQuery(id, new FlowPrintRenderBo { DataId = DataId }),
            CancellationToken.None).AsTask());

        Assert.Contains("单据不存在", error.Message);
        Assert.Equal(readCount, _files.ReadCount);
    }

    [Fact]
    public async Task 渲染_模板与单据固化版本不一致时拒绝()
    {
        _files.Put(TemplateOssId, BuildDocx("模板"), "leave.docx");
        var id = await new AddFlowPrintTemplateCommandHandler(_repository, _files)
            .Handle(new AddFlowPrintTemplateCommand(NewBody()), CancellationToken.None);
        await _fsql.Insert(new FlowFormData
        {
            Id = DataId,
            FormId = FormId,
            FormVersionId = VersionId + 1,
            DefinitionId = 1,
            InstanceId = 1,
            BusinessId = "leave-version",
            CreateBy = 100,
            CreateDept = 10
        }).ExecuteAffrowsAsync();
        await SeedInstanceAsync(FormId);

        var error = await Assert.ThrowsAsync<ServiceException>(() => RenderHandler().Handle(
            new RenderFlowPrintTemplateQuery(id, new FlowPrintRenderBo { DataId = DataId }),
            CancellationToken.None).AsTask());

        Assert.Contains("固化的表单版本不一致", error.Message);
    }

    [Fact]
    public async Task 新增与渲染_Word模板统一10MB上限()
    {
        var oversized = new byte[PrintTemplateLimits.WordBytes + 1];
        _files.Put(TemplateOssId, oversized, "leave.docx");
        var saveError = await Assert.ThrowsAsync<ServiceException>(() =>
            new AddFlowPrintTemplateCommandHandler(_repository, _files)
                .Handle(new AddFlowPrintTemplateCommand(NewBody()), CancellationToken.None).AsTask());
        Assert.Contains("10MB", saveError.Message);

        var renderError = await Assert.ThrowsAsync<ServiceException>(() =>
            _renderer.RenderAsync(new DocumentRenderRequest(PrintTemplateEngine.Word, oversized,
                new Dictionary<string, string>(), new Dictionary<string, object?>(),
                OutputFormat: DocumentOutputFormat.Docx), CancellationToken.None));
        Assert.Contains("10MB", renderError.Message);
    }

    [Fact]
    public async Task 新增_HTML模板统一2MB上限()
    {
        var oversized = Encoding.UTF8.GetBytes(new string('x', (int)PrintTemplateLimits.HtmlBytes + 1));
        _files.Put(TemplateOssId, oversized, "leave.html");

        var error = await Assert.ThrowsAsync<ServiceException>(() =>
            new AddFlowPrintTemplateCommandHandler(_repository, _files)
                .Handle(new AddFlowPrintTemplateCommand(NewBody(engine: PrintTemplateEngine.Html)),
                    CancellationToken.None).AsTask());
        Assert.Contains("2MB", error.Message);
    }

    [Fact]
    public async Task 渲染_DOCX条目数超过1024拒绝()
    {
        var error = await Assert.ThrowsAsync<ServiceException>(() =>
            RenderZipAsync(BuildZip(1025, 1)));
        Assert.Contains("条目过多", error.Message);
    }

    [Fact]
    public async Task 渲染_DOCX单条目解压超过32MB拒绝()
    {
        var error = await Assert.ThrowsAsync<ServiceException>(() =>
            RenderZipAsync(BuildZip(1, 32L * 1024 * 1024 + 1)));
        Assert.Contains("超过 32MB", error.Message);
    }

    [Fact]
    public async Task 渲染_DOCX总解压超过64MB拒绝()
    {
        var error = await Assert.ThrowsAsync<ServiceException>(() =>
            RenderZipAsync(BuildZip(3, 22L * 1024 * 1024)));
        Assert.Contains("全部条目解压后超过 64MB", error.Message);
    }

    private Task<DocumentRenderResult> RenderZipAsync(byte[] template)
        => _renderer.RenderAsync(new DocumentRenderRequest(PrintTemplateEngine.Word, template,
            new Dictionary<string, string>(), new Dictionary<string, object?>(),
            OutputFormat: DocumentOutputFormat.Docx), CancellationToken.None);

    private static byte[] BuildZip(int entryCount, long entryBytes)
    {
        using var output = new MemoryStream();
        using (var archive = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            var buffer = new byte[81920];
            for (var index = 0; index < entryCount; index++)
            {
                using var entry = archive.CreateEntry($"part{index}.bin", CompressionLevel.Optimal).Open();
                var remaining = entryBytes;
                while (remaining > 0)
                {
                    var count = (int)Math.Min(buffer.Length, remaining);
                    entry.Write(buffer, 0, count);
                    remaining -= count;
                }
            }
        }
        return output.ToArray();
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
            Data = "{\"applicant\":\"张三\",\"leaveDays\":3}",
            CreateBy = 100,
            CreateDept = 10
        }).ExecuteAffrowsAsync();
        await SeedInstanceAsync(FormId);
    }

    private Task<int> SeedInstanceAsync(long formId) => _fsql.Insert(new FlowInstance
    {
        Id = 1,
        DefinitionId = 1,
        BusinessId = formId == FormId ? "leave-1" : "other-1",
        NodeType = WorkflowNodeType.Between,
        NodeCode = "apply",
        NodeName = "申请",
        FlowStatus = WorkflowStatus.Finish,
        ActivityStatus = WorkflowActivityStatus.Active,
        CreateBy = 100,
        CreateDept = 10
    }).ExecuteAffrowsAsync();

    private sealed class FakeStoredFileReader : IStoredFileReader
    {
        private readonly Dictionary<long, StoredFileContent> _files = [];
        public int ReadCount { get; private set; }

        public void Put(long ossId, byte[] content, string fileName)
            => _files[ossId] = new StoredFileContent(content, null, fileName);

        public Task<StoredFileContent?> ReadAsync(long ossId, CancellationToken ct = default)
        {
            ReadCount++;
            return Task.FromResult(_files.TryGetValue(ossId, out var file) ? file : null);
        }
    }

    private sealed class FakeCurrentUser : ICurrentUser
    {
        public LoginUser? LoginUser { get; set; }
    }

    private sealed class FakeDataScope : IDataScopeService
    {
        public Task<IReadOnlyList<long>> GetRoleCustomAsync(long roleId, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<long>>([10]);

        public Task<IReadOnlyList<long>> GetDeptAndChildAsync(long deptId, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<long>>([deptId]);
    }

    private static LoginUser User(long userId, string dataScope)
    {
        var user = new LoginUser
        {
            UserId = userId,
            Username = $"u{userId}",
            DeptId = 10,
            Roles = [new RoleDto(1, "角色", "role", dataScope, "0")]
        };
        return user;
    }
}
