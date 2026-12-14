using Microsoft.Extensions.Options;

using NSubstitute;

using MudAdmin.Api.Contracts.Auth;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Dictionaries;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Api.Contracts.Translation;
using MudAdmin.SharedKernel.Attributes;
using MudAdmin.Application.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.Documents.Excel;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Options;

using MudAdmin.UnitTests.Testing;
namespace MudAdmin.UnitTests.SystemManagement.Rbac;

/// <summary>用户导入用例测试（新增/更新/超管保护/失败汇总/Excel 行级错误合并）。</summary>
public class SysUserImportCommandHandlerTests
{
    private static ExcelExporter Exporter()
        => new ExcelExporter(ExcelTestSupport.DictStub(), Options.Create(new DisplayOptions()),
            Options.Create(new ExcelOptions()));

    private static ExcelImporter Importer() => new ExcelImporter(Options.Create(new ExcelOptions()));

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

    /// <summary>构造"必填列留空"的原始工作簿（绕过导出器的必填校验）</summary>
    private static byte[] BuildFileWithBlankRequiredRow()
        => ExcelTestSupport.Build(["部门名称", "用户账号", "用户昵称", "用户邮箱", "手机号码", "用户性别", "账号状态"],
            r =>
            {
                r.CreateCell(0).SetCellValue("研发部");
                r.CreateCell(1).SetCellValue("zhangsan");
                r.CreateCell(2).SetCellValue("张三");
            },
            r =>
            {
                r.CreateCell(0).SetCellValue("研发部");
                r.CreateCell(1).SetCellValue(string.Empty);
                r.CreateCell(2).SetCellValue("李四");
            });

    private static ISysConfigRepository Config(string initPassword)
    {
        var repository = Substitute.For<ISysConfigRepository>();
        repository.GetByKeyAsync("sys.user.initPassword", Arg.Any<CancellationToken>())
            .Returns(new SysConfig { ConfigKey = "sys.user.initPassword", ConfigValue = initPassword });
        return repository;
    }

    private sealed record ImportTestHarness(
        ImportSysUserCommandHandler Handler,
        ISysUserRepository Users,
        IUserSessionManager Sessions,
        ITranslationCacheInvalidator Translations);

    private static ImportTestHarness Build(string initPassword = "Init@123")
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

        var sessions = Substitute.For<IUserSessionManager>();
        var translations = Substitute.For<ITranslationCacheInvalidator>();
        var handler = new ImportSysUserCommandHandler(users, deptReader,
            Substitute.For<ISysDeptRepository>(), Config(initPassword), dictService, hasher, Importer(),
            currentUser, sessions, translations);
        return new ImportTestHarness(handler, users, sessions, translations);
    }

    [Fact]
    public async Task 新账号应使用初始化密码落库()
    {
        var harness = Build();
        var file = await BuildFileAsync(("zhangsan", "张三", "研发部"));

        var result = await harness.Handler.Handle(new ImportSysUserCommand(file, false), CancellationToken.None);

        Assert.Equal(1, result.SuccessNum);
        Assert.False(result.HasFailure);
        await harness.Users.Received(1).AddAsync(
            Arg.Is<SysUser>(u => u.UserName == "zhangsan" && u.Password == "$2a$10$init" && u.DeptId == 100L),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 账号已存在且不允许更新应记失败()
    {
        var harness = Build();
        harness.Users.GetByUserNameAsync("zhangsan", Arg.Any<CancellationToken>())
            .Returns(SysUser.Create("zhangsan", "张三", null, null, null, null, null, null, "hash",
                SystemConstants.Normal, null));
        var file = await BuildFileAsync(("zhangsan", "张三", "研发部"));

        var result = await harness.Handler.Handle(new ImportSysUserCommand(file, false), CancellationToken.None);

        Assert.Equal(1, result.FailureNum);
        Assert.Contains("账号已存在", result.Analysis);
        await harness.Users.DidNotReceive().UpdateAsync(Arg.Any<SysUser>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 允许更新时应更新昵称()
    {
        var harness = Build();
        var existing = SysUser.Create("zhangsan", "旧昵称", null, null, null, null, null, null, "hash",
            SystemConstants.Normal, null);
        existing.UserId = 9;
        harness.Users.GetByUserNameAsync("zhangsan", Arg.Any<CancellationToken>()).Returns(existing);
        harness.Users.UpdateAsync(Arg.Any<SysUser>(), Arg.Any<CancellationToken>()).Returns(true);
        var file = await BuildFileAsync(("zhangsan", "新昵称", "研发部"));

        var result = await harness.Handler.Handle(new ImportSysUserCommand(file, true), CancellationToken.None);

        Assert.Equal(1, result.SuccessNum);
        Assert.Equal("新昵称", existing.NickName);
        await harness.Sessions.Received(1).RefreshByUserAsync(9, Arg.Any<CancellationToken>());
        await harness.Translations.Received(1).InvalidateAsync(TranslationTypes.UserIdToName, 9,
            Arg.Any<CancellationToken>());
        await harness.Translations.Received(1).InvalidateAsync(TranslationTypes.UserIdToNickname, 9,
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 更新超级管理员应记失败()
    {
        var harness = Build();
        var admin = SysUser.Create("admin", "管理员", null, null, null, null, null, null, "hash",
            SystemConstants.Normal, null);
        admin.UserId = SystemConstants.SuperAdminUserId;
        harness.Users.GetByUserNameAsync("admin", Arg.Any<CancellationToken>()).Returns(admin);
        var file = await BuildFileAsync(("admin", "管理员", "研发部"));

        var result = await harness.Handler.Handle(new ImportSysUserCommand(file, true), CancellationToken.None);

        Assert.Equal(1, result.FailureNum);
        Assert.Contains("不允许操作超级管理员用户", result.Analysis);
    }

    [Fact]
    public async Task Excel行级错误应进入失败汇总且不影响其他行()
    {
        var harness = Build();
        var result = await harness.Handler.Handle(
            new ImportSysUserCommand(BuildFileWithBlankRequiredRow(), false), CancellationToken.None);

        Assert.Equal(1, result.SuccessNum);
        Assert.Equal(1, result.FailureNum);
        Assert.Equal(2, result.Total);
        Assert.Contains("必填", result.Analysis);
        Assert.Contains("用户账号", result.Analysis);
        await harness.Users.Received(1).AddAsync(Arg.Any<SysUser>(), Arg.Any<CancellationToken>());
    }
}
