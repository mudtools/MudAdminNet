using System.Net;

using NPOI.SS.UserModel;
using NPOI.XSSF.UserModel;

using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;

using MudAdmin.IntegrationTests.Testing;
namespace MudAdmin.IntegrationTests.Business;

/// <summary>
/// 导出端点端到端（SQLite 临时库 + 本机 Redis + 真实请求管道）：
/// 守护"筛选参数经 query 绑定生效"与"响应 MIME/文件名为 xlsx 附件"两条契约。
/// 需本机 Redis（会话/权限走真实端口），故不进 gate.ps1 的离线子集：
/// <c>dotnet test --filter "Requires!=Redis"</c> 可排除。
/// </summary>
[Trait("Category", "E2E")]
[Trait("Requires", "Redis")]
public sealed class ExcelExportEndpointTests(WorkflowE2EHostFactory factory)
    : IClassFixture<WorkflowE2EHostFactory>
{
    private const long DeptId = 100;

    [Fact(DisplayName = "EXPORT-01 用户导出按 query 筛选生效且应答为 xlsx 附件")]
    public async Task Export01_UserExportBindsQuery()
    {
        SeedUsers();
        var client = await factory.CreateClientForAsync(
            WorkflowE2EHostFactory.NewUser(SystemConstants.SuperAdminUserId, DeptId, "system:user:export"));

        // 用未匹配的关键字：导出结果应为 0 行（表头仍在），证明筛选真的进到了查询
        var empty = await client.PostAsync("/system/user/export?userName=__no_such_user__", null);
        Assert.Equal(HttpStatusCode.OK, empty.StatusCode);
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            empty.Content.Headers.ContentType?.MediaType);
        var disposition = empty.Content.Headers.ContentDisposition?.ToString() ?? string.Empty;
        Assert.Contains("attachment", disposition);
        Assert.Contains(".xlsx", disposition);
        Assert.Equal(0, ReadSheet(await empty.Content.ReadAsByteArrayAsync()).LastRowNum);

        // 精确命中：只有 1 条数据行
        var hit = await client.PostAsync("/system/user/export?userName=export_probe_one", null);
        Assert.Equal(HttpStatusCode.OK, hit.StatusCode);
        var sheet = ReadSheet(await hit.Content.ReadAsByteArrayAsync());
        Assert.Equal(1, sheet.LastRowNum);
        Assert.Contains("export_probe_one", ReadStrings(await hit.Content.ReadAsByteArrayAsync()));
    }

    [Fact(DisplayName = "EXPORT-02 导入模板应答为中文文件名的 xlsx")]
    public async Task Export02_ImportTemplate()
    {
        var client = await factory.CreateClientForAsync(
            WorkflowE2EHostFactory.NewUser(SystemConstants.SuperAdminUserId, DeptId, "system:user:import"));

        var response = await client.PostAsync("/system/user/importTemplate", null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            response.Content.Headers.ContentType?.MediaType);
        var disposition = response.Content.Headers.ContentDisposition?.ToString() ?? string.Empty;
        Assert.Contains("attachment", disposition);
        Assert.Contains(".xlsx", disposition);
        Assert.Equal(0, ReadSheet(await response.Content.ReadAsByteArrayAsync()).LastRowNum);
    }

    private void SeedUsers()
    {
        var raw = factory.Raw;
        raw.Delete<SysUser>().Where(a => a.UserName == "export_probe_one" || a.UserName == "export_probe_two")
            .ExecuteAffrows();
        raw.Insert(new List<SysUser>
        {
            NewUser(9101, "export_probe_one"),
            NewUser(9102, "export_probe_two")
        }).ExecuteAffrows();
    }

    private static SysUser NewUser(long userId, string userName) => new()
    {
        UserId = userId,
        DeptId = DeptId,
        UserName = userName,
        NickName = userName,
        UserType = "sys_user",
        Status = SystemConstants.Normal,
        DelFlag = "0",
        Version = 1,
        CreateBy = SystemConstants.SuperAdminUserId,
        CreateTime = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)
    };

    private static ISheet ReadSheet(byte[] content)
        => WorkbookFactory.Create(new MemoryStream(content)).GetSheetAt(0);

    private static string ReadStrings(byte[] content)
    {
        using var stream = new MemoryStream(content);
        using var archive = new System.IO.Compression.ZipArchive(stream,
            System.IO.Compression.ZipArchiveMode.Read);
        var entry = archive.GetEntry("xl/sharedStrings.xml");
        if (entry is null)
        {
            return string.Empty;
        }

        using var reader = new StreamReader(entry.Open());
        return reader.ReadToEnd();
    }
}
