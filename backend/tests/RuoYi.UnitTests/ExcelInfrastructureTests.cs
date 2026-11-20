using NSubstitute;
using RuoYi.Api.Contracts.Context;
using RuoYi.Api.Contracts.Dictionaries;
using RuoYi.Api.Contracts.Dtos.System;
using RuoYi.Api.Contracts.Security;
using RuoYi.Api.Contracts.Excel;
using RuoYi.Api.Contracts.Notifications;
using RuoYi.Api.Contracts.Persistence;
using RuoYi.Application.System;
using RuoYi.Application.System.Ports;
using RuoYi.Domain.System;
using RuoYi.Infrastructure.Excel;
using RuoYi.SharedKernel.Constants;
using RuoYi.SharedKernel.Excel;
using RuoYi.SharedKernel.Exceptions;

namespace RuoYi.UnitTests;

/// <summary>Excel 映射层测试（导出写入 / 导入读取 / 字典与转换表达式）。</summary>
public class ExcelInfrastructureTests
{
    /// <summary>测试用导出模型：覆盖字符串、数值、日期与转换表达式</summary>
    private sealed class SampleRow
    {
        [ExcelColumn("编码", Order = 1, Required = true)]
        public string? Code { get; set; }

        [ExcelColumn("数量", Order = 2)]
        public int? Amount { get; set; }

        [ExcelColumn("状态", Order = 3, ReadConverterExp = "0=正常,1=停用")]
        public string? Status { get; set; }

        [ExcelColumn("时间", Order = 4)]
        public DateTime? CreatedAt { get; set; }
    }

    private static ExcelExporter Exporter()
    {
        var dict = Substitute.For<IDictService>();
        dict.GetDictLabelAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<string?>(),
            Arg.Any<CancellationToken>()).Returns((string?)null);
        return new ExcelExporter(dict, Microsoft.Extensions.Options.Options.Create(new RuoYi.SharedKernel.Options.DisplayOptions()));
    }

    [Fact]
    public async Task 导出再导入应保持字段一致()
    {
        var rows = new List<SampleRow>
        {
            new() { Code = "A-1", Amount = 12, Status = "0", CreatedAt = new DateTime(2026, 1, 2, 3, 4, 5) },
            new() { Code = "B-2", Amount = null, Status = "1", CreatedAt = null }
        };

        var bytes = await Exporter().ExportAsync(rows, "样例");
        Assert.NotEmpty(bytes);

        using var stream = new MemoryStream(bytes);
        var imported = new ExcelImporter().Import<SampleRow>(stream);

        Assert.Equal(2, imported.Count);
        Assert.Equal("A-1", imported[0].Code);
        Assert.Equal(12, imported[0].Amount);
        Assert.Equal("0", imported[0].Status);
        Assert.Equal(new DateTime(2026, 1, 2, 3, 4, 5), imported[0].CreatedAt);
        Assert.Equal("B-2", imported[1].Code);
        Assert.Null(imported[1].Amount);
        Assert.Equal("1", imported[1].Status);
    }

    [Fact]
    public async Task 导出应按转换表达式输出标签()
    {
        var bytes = await Exporter().ExportAsync(
            new List<SampleRow> { new() { Code = "A", Status = "1" } }, "样例");

        using var stream = new MemoryStream(bytes);
        var imported = new ExcelImporter().Import<SampleRow>(stream);
        // 导入端把标签反查回值，闭环验证导出的是"停用"而非"1"
        Assert.Equal("1", Assert.Single(imported).Status);

        Assert.Contains("停用", ReadAllText(bytes));
    }

    [Fact]
    public void 导入缺少必填列应报错()
    {
        var importer = new ExcelImporter();
        var empty = BuildWorkbookBytes(("其他列", "值"));

        using var stream = new MemoryStream(empty);
        var ex = Assert.Throws<ServiceException>(() => importer.Import<SampleRow>(stream));
        Assert.Contains("缺少必填列", ex.Message);
    }

    [Fact]
    public void 导入空表应返回空集合()
    {
        var bytes = BuildWorkbookBytes(("编码", string.Empty), ("数量", string.Empty), ("状态", string.Empty),
            ("时间", string.Empty));

        using var stream = new MemoryStream(bytes);
        var rows = new ExcelImporter().Import<SampleRow>(stream);
        Assert.Empty(rows);
    }

    /// <summary>构造仅含表头的 xlsx（用于缺列/空表用例）</summary>
    private static byte[] BuildWorkbookBytes(params (string Header, string Value)[] header)
    {
        using var workbook = new NPOI.XSSF.UserModel.XSSFWorkbook();
        var sheet = workbook.CreateSheet("Sheet1");
        var row = sheet.CreateRow(0);
        for (var i = 0; i < header.Length; i++)
        {
            row.CreateCell(i).SetCellValue(header[i].Header);
        }

        using var buffer = new MemoryStream();
        workbook.Write(buffer, true);
        return buffer.ToArray();
    }

    /// <summary>在 xlsx 字节流中检索文本（粗略校验标签写入；xlsx 为 zip，共享字符串表为明文）</summary>
    private static string ReadAllText(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes);
        using var archive = new System.IO.Compression.ZipArchive(stream, System.IO.Compression.ZipArchiveMode.Read);
        var entry = archive.GetEntry("xl/sharedStrings.xml");
        if (entry is null)
        {
            return string.Empty;
        }

        using var reader = new StreamReader(entry.Open());
        return reader.ReadToEnd();
    }
}

/// <summary>用户导入用例测试（新增/更新/超管保护/失败汇总）。</summary>
public class SysUserImportCommandHandlerTests
{
    private static IExcelExporter Exporter()
    {
        var dict = Substitute.For<IDictService>();
        dict.GetDictLabelAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<string?>(),
            Arg.Any<CancellationToken>()).Returns((string?)null);
        return new ExcelExporter(dict, Microsoft.Extensions.Options.Options.Create(new RuoYi.SharedKernel.Options.DisplayOptions()));
    }

    private static async Task<byte[]> BuildFileAsync(params (string UserName, string NickName, string Dept)[] rows)
    {
        var models = rows.Select(r => new SysUserImportVo
        {
            UserName = r.UserName,
            NickName = r.NickName,
            DeptName = r.Dept
        }).ToList();
        return await Exporter().ExportAsync(models, "用户数据");
    }

    private static ISysConfigRepository Config(string initPassword)
    {
        var repository = Substitute.For<ISysConfigRepository>();
        repository.GetByKeyAsync("sys.user.initPassword", Arg.Any<CancellationToken>())
            .Returns(new SysConfig { ConfigKey = "sys.user.initPassword", ConfigValue = initPassword });
        return repository;
    }

    private static (ImportSysUserCommandHandler Handler, ISysUserRepository Users) Build(
        string initPassword = "Init@123")
    {
        var users = Substitute.For<ISysUserRepository>();
        var deptReader = Substitute.For<ISysDeptReader>();
        deptReader.GetIdByNameAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(100L);

        var dictService = Substitute.For<IDictService>();
        dictService.GetDictValueAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<string?>(),
            Arg.Any<CancellationToken>()).Returns((string?)null);

        var hasher = Substitute.For<IPasswordVerifier>();
        hasher.Hash(Arg.Any<string>()).Returns("$2a$10$init");

        var currentUser = Substitute.For<ICurrentUser>();
        currentUser.UserId.Returns(1L);
        currentUser.IsAdmin.Returns(true);

        return (new ImportSysUserCommandHandler(users, deptReader, Substitute.For<ISysDeptRepository>(),
            Config(initPassword), dictService, hasher, new ExcelImporter(), currentUser), users);
    }

    [Fact]
    public async Task 新账号应使用初始化密码落库()
    {
        var (handler, users) = Build();
        var file = await BuildFileAsync(("zhangsan", "张三", "研发部"));

        var result = await handler.Handle(new ImportSysUserCommand(file, false), CancellationToken.None);

        Assert.Equal(1, result.SuccessNum);
        Assert.False(result.HasFailure);
        await users.Received(1).AddAsync(
            Arg.Is<SysUser>(u => u.UserName == "zhangsan" && u.Password == "$2a$10$init" && u.DeptId == 100L),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 账号已存在且不允许更新应记失败()
    {
        var (handler, users) = Build();
        users.GetByUserNameAsync("zhangsan", Arg.Any<CancellationToken>())
            .Returns(SysUser.Create("zhangsan", "张三", null, null, null, null, null, null, "hash",
                SystemConstants.NORMAL, null));
        var file = await BuildFileAsync(("zhangsan", "张三", "研发部"));

        var result = await handler.Handle(new ImportSysUserCommand(file, false), CancellationToken.None);

        Assert.Equal(1, result.FailureNum);
        Assert.Contains("账号已存在", result.Analysis);
        await users.DidNotReceive().UpdateAsync(Arg.Any<SysUser>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 允许更新时应更新昵称()
    {
        var (handler, users) = Build();
        var existing = SysUser.Create("zhangsan", "旧昵称", null, null, null, null, null, null, "hash",
            SystemConstants.NORMAL, null);
        existing.UserId = 9;
        users.GetByUserNameAsync("zhangsan", Arg.Any<CancellationToken>()).Returns(existing);
        users.UpdateAsync(Arg.Any<SysUser>(), Arg.Any<CancellationToken>()).Returns(true);
        var file = await BuildFileAsync(("zhangsan", "新昵称", "研发部"));

        var result = await handler.Handle(new ImportSysUserCommand(file, true), CancellationToken.None);

        Assert.Equal(1, result.SuccessNum);
        Assert.Equal("新昵称", existing.NickName);
    }

    [Fact]
    public async Task 更新超级管理员应记失败()
    {
        var (handler, users) = Build();
        var admin = SysUser.Create("admin", "管理员", null, null, null, null, null, null, "hash",
            SystemConstants.NORMAL, null);
        admin.UserId = SystemConstants.SUPER_ADMIN_USER_ID;
        users.GetByUserNameAsync("admin", Arg.Any<CancellationToken>()).Returns(admin);
        var file = await BuildFileAsync(("admin", "管理员", "研发部"));

        var result = await handler.Handle(new ImportSysUserCommand(file, true), CancellationToken.None);

        Assert.Equal(1, result.FailureNum);
        Assert.Contains("不允许操作超级管理员用户", result.Analysis);
    }
}
