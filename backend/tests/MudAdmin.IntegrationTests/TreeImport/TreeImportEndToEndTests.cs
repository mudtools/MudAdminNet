using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;

using MudAdmin.Domain.System;
using MudAdmin.Modules.DocumentLibrary.Domain;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Seeding;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.TreeImport;

using NPOI.SS.UserModel;
using NPOI.XSSF.UserModel;

using StackExchange.Redis;

using MudAdmin.IntegrationTests.Testing;
namespace MudAdmin.IntegrationTests.TreeImport;

/// <summary>
/// 树形批量导入端到端：真实组合根 + SQLite 临时库 + 本机 Redis（会话/防重走真实端口）。
/// 覆盖三结构的文本通道、部门 Excel 全链路（模板 → 解析 → 入库 → 底稿回读）、
/// 文档分类编码自动生成与显式编码、以及重复/超长/父停用三类错误的零落库。
/// 需本机 Redis，故只进 Full 配置：<c>dotnet test --filter "Category=E2E"</c>。
/// </summary>
[Trait("Category", "E2E")]
[Trait("Requires", "Redis")]
public sealed class TreeImportEndToEndTests(WorkflowE2EHostFactory factory)
    : IClassFixture<WorkflowE2EHostFactory>, IAsyncLifetime
{
    private static readonly string[] ImportPermissions =
        ["system:dept:add", "document:category:add", "workflow:category:add"];

    private const long DisabledDeptId = 990_000_001L;

    public async Task InitializeAsync()
    {
        var redis = factory.Services.GetRequiredService<IConnectionMultiplexer>();
        await redis.GetDatabase().ExecuteAsync("FLUSHDB");
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact(DisplayName = "TREE-E2E-01 三结构文本通道：预览后入库且祖先链正确")]
    public async Task Text01_ThreeStructuresRoundTrip()
    {
        var suffix = NewSuffix();
        var client = await AdminAsync();

        var deptRoot = $"总部{suffix}";
        var deptChild = $"人力资源部{suffix}";
        var deptPreview = await PostTextAsync(client, "/system/dept/import/parse-text",
            $"{deptRoot}\n{deptRoot}/{deptChild}");
        AssertPreview(deptPreview, totalRows: 2, validRows: 2, errorCount: 0);

        var deptResult = await PostTextAsync(client, "/system/dept/import/text",
            $"{deptRoot}\n{deptRoot}/{deptChild}");
        Assert.True(deptResult.GetProperty("success").GetBoolean());
        Assert.Equal(2, deptResult.GetProperty("successRows").GetInt32());

        var rootDept = factory.Raw.Select<SysDept>().Where(item => item.DeptName == deptRoot).First();
        var childDept = factory.Raw.Select<SysDept>().Where(item => item.DeptName == deptChild).First();
        Assert.Equal(0, rootDept.ParentId);
        Assert.Equal(SystemConstants.RootDeptAncestors, rootDept.Ancestors);
        Assert.Equal(rootDept.DeptId, childDept.ParentId);
        Assert.Equal($"{SystemConstants.RootDeptAncestors},{rootDept.DeptId}", childDept.Ancestors);

        var docRoot = $"公司制度{suffix}";
        var docChild = $"红线清单{suffix}";
        var docResult = await PostTextAsync(client, "/document/category/import/text",
            $"{docRoot}\n{docRoot}/{docChild}");
        Assert.True(docResult.GetProperty("success").GetBoolean());
        var rootCategory = factory.Raw.Select<DocumentCategory>().Where(item => item.Name == docRoot).First();
        var childCategory = factory.Raw.Select<DocumentCategory>().Where(item => item.Name == docChild).First();
        Assert.Equal(0, rootCategory.ParentId);
        Assert.Equal(rootCategory.Id, childCategory.ParentId);

        var flowRoot = $"流程分类{suffix}";
        var flowChild = $"子分类{suffix}";
        var flowResult = await PostTextAsync(client, "/workflow/category/import/text",
            $"{flowRoot}\n{flowRoot}/{flowChild}");
        Assert.True(flowResult.GetProperty("success").GetBoolean());
        var rootFlow = factory.Raw.Select<FlowCategory>().Where(item => item.CategoryName == flowRoot).First();
        var childFlow = factory.Raw.Select<FlowCategory>().Where(item => item.CategoryName == flowChild).First();
        Assert.Equal(rootFlow.CategoryId, childFlow.ParentId);
        Assert.Equal($"{FlowCategory.RootAncestors},{rootFlow.CategoryId}", childFlow.Ancestors);
    }

    [Fact(DisplayName = "TREE-E2E-02 部门 Excel 全链路：模板表头在前 → 解析 → 入库 → 底稿回读")]
    public async Task Excel02_DeptTemplateParseImportAndDraftRoundTrip()
    {
        var suffix = NewSuffix();
        var client = await AdminAsync();

        using var templateResponse = await client.GetAsync("/system/dept/import/template");
        Assert.Equal(HttpStatusCode.OK, templateResponse.StatusCode);
        Assert.Contains(".xlsx", templateResponse.Content.Headers.ContentDisposition?.ToString()
            ?? string.Empty);
        var templateBytes = await templateResponse.Content.ReadAsByteArrayAsync();
        Assert.Equal("节点路径", ReadSheet(templateBytes).GetRow(0)?.GetCell(0)?.ToString());

        var rootPath = $"集团{suffix}";
        var childPath = $"{rootPath}/财务共享{suffix}";
        var workbook = BuildWorkbook(
            ["节点路径", "排序", "部门类别", "联系电话", "邮箱"],
            [
                [rootPath],
                [childPath, 5, "职能", "13800001111", "caiwu@example.com"]
            ]);

        var preview = await PostExcelAsync(client, "/system/dept/import/parse", workbook);
        AssertPreview(preview, totalRows: 2, validRows: 2, errorCount: 0);
        Assert.Equal(1, preview.GetProperty("nodes")[0].GetProperty("depth").GetInt32());
        Assert.Equal(2, preview.GetProperty("nodes")[1].GetProperty("depth").GetInt32());

        var result = await PostExcelAsync(client, "/system/dept/import", workbook);
        Assert.True(result.GetProperty("success").GetBoolean());
        Assert.Equal(2, result.GetProperty("successRows").GetInt32());

        var root = factory.Raw.Select<SysDept>().Where(item => item.DeptName == rootPath.Split('/')[0]).First();
        var child = factory.Raw.Select<SysDept>().Where(item => item.DeptName == childPath.Split('/').Last()).First();
        Assert.Equal(5, child.OrderNum);
        Assert.Equal("职能", child.DeptCategory);
        Assert.Equal("13800001111", child.Phone);
        Assert.Equal("caiwu@example.com", child.Email);

        using var draftResponse = await client.GetAsync("/system/dept/import/tree-template");
        Assert.Equal(HttpStatusCode.OK, draftResponse.StatusCode);
        var draftBytes = await draftResponse.Content.ReadAsByteArrayAsync();
        var paths = ReadColumn0(ReadSheet(draftBytes));
        Assert.Contains(rootPath, paths);
        Assert.Contains(childPath, paths);
    }

    [Fact(DisplayName = "TREE-E2E-03 文档分类 Excel：显式编码大写生效、留空自动生成并在预览回显")]
    public async Task Excel03_DocumentCategoryCodes()
    {
        var suffix = NewSuffix();
        var client = await AdminAsync();
        var rootPath = $"知识库{suffix}";
        var childPath = $"{rootPath}/操作手册{suffix}";

        var result = await PostExcelAsync(client, "/document/category/import",
            BuildWorkbook(
                ["节点路径", "分类编码", "排序", "颜色", "图标", "描述"],
                [
                    [rootPath, $"DOC-{suffix.ToUpperInvariant()}", 1, "#ff8800", "book", "制度文件"],
                    [childPath, null, 2, null, null, null]
                ]));
        Assert.True(result.GetProperty("success").GetBoolean());

        var categories = factory.Raw.Select<DocumentCategory>()
            .Where(item => item.Name == rootPath.Split('/')[0] || item.Name == childPath.Split('/').Last())
            .ToList();
        Assert.Equal(2, categories.Count);
        Assert.Equal($"DOC-{suffix.ToUpperInvariant()}",
            categories.Single(item => item.Name == rootPath.Split('/')[0]).Code);
        Assert.False(string.IsNullOrWhiteSpace(
            categories.Single(item => item.Name == childPath.Split('/').Last()).Code));
        Assert.Equal("#ff8800", categories.Single(item => item.Name == rootPath.Split('/')[0]).Color);
    }

    [Fact(DisplayName = "TREE-E2E-04 批次内重复：预览报错且入库零落库")]
    public async Task Error04_DuplicateInBatchRollsBack()
    {
        var suffix = NewSuffix();
        var client = await AdminAsync();
        var root = $"重复根部{suffix}";
        var child = $"同名子节点{suffix}";
        var text = $"{root}\n{root}/{child}\n{root}/{child}";

        var preview = await PostTextAsync(client, "/system/dept/import/parse-text", text);
        Assert.True(preview.GetProperty("errorCount").GetInt32() >= 1);
        Assert.Contains(TreeImportErrorCodes.DuplicateInSheet,
            ReadErrorCodes(preview));

        var result = await PostTextAsync(client, "/system/dept/import/text", text);
        Assert.False(result.GetProperty("success").GetBoolean());
        Assert.Equal(0, result.GetProperty("successRows").GetInt32());
        Assert.Equal(TreeImportErrorCodes.DuplicateInSheet, ReadErrorCodes(result)[0]);
        Assert.Equal(0, factory.Raw.Select<SysDept>().Where(item => item.DeptName == root).Count());
    }

    [Fact(DisplayName = "TREE-E2E-05 选填列超长：FIELD_TOO_LONG 定位到行且零落库")]
    public async Task Error05_FieldTooLongRollsBack()
    {
        var suffix = NewSuffix();
        var client = await AdminAsync();
        var path = $"超长电话{suffix}";

        var workbook = BuildWorkbook(
            ["节点路径", "排序", "部门类别", "联系电话", "邮箱"],
            [[path, null, null, new string('1', SysDept.MaxPhoneLength + 1), null]]);

        var preview = await PostExcelAsync(client, "/system/dept/import/parse", workbook);
        Assert.Equal(1, preview.GetProperty("errorCount").GetInt32());
        Assert.Contains(TreeImportErrorCodes.FieldTooLong, ReadErrorCodes(preview));

        var result = await PostExcelAsync(client, "/system/dept/import", workbook);
        Assert.False(result.GetProperty("success").GetBoolean());
        Assert.Contains(TreeImportErrorCodes.FieldTooLong, ReadErrorCodes(result));
        Assert.Equal(0, factory.Raw.Select<SysDept>().Where(item => item.DeptName == path).Count());
    }

    [Fact(DisplayName = "TREE-E2E-06 父级已停用：PARENT_DISABLED 拒绝新增子部门")]
    public async Task Error06_ParentDisabledRejected()
    {
        var suffix = NewSuffix();
        var client = await AdminAsync();
        var disabledName = $"停用部门{suffix}";
        var disabled = SysDept.Create(0, disabledName, null, 1, null, null, null,
            SystemConstants.Disable, SystemConstants.RootDeptAncestors);
        disabled.DeptId = DisabledDeptId;
        factory.Raw.Insert(disabled).ExecuteAffrows();

        var result = await PostTextAsync(client, "/system/dept/import/text", $"{disabledName}/子部门{suffix}");
        Assert.False(result.GetProperty("success").GetBoolean());
        Assert.Contains(TreeImportErrorCodes.ParentDisabled, ReadErrorCodes(result));
        Assert.Equal(0, factory.Raw.Select<SysDept>()
            .Where(item => item.DeptName == $"子部门{suffix}").Count());
    }

    [Fact(DisplayName = "TREE-E2E-07 非超管缺少导入权限：HTTP 200 + 业务码 403")]
    public async Task Auth07_MissingPermissionForbidden()
    {
        const long userId = 990_000_101L;
        var client = await factory.CreateClientForAsync(WorkflowE2EHostFactory.NewUser(
            userId, InstallSeedData.AdminDeptId, "system:dept:list"));

        using var response = await client.PostAsJsonAsync("/system/dept/import/text", new { text = "任意节点" });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var payload = JsonElement.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(403, payload.GetProperty("code").GetInt32());
    }

    private async Task<HttpClient> AdminAsync()
    {
        return await factory.CreateClientForAsync(WorkflowE2EHostFactory.NewUser(
            SystemConstants.SuperAdminUserId, 500, ImportPermissions));
    }

    private static async Task<JsonElement> PostTextAsync(HttpClient client, string url, string text)
    {
        using var response = await client.PostAsJsonAsync(url, new { text });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadDataAsync(response);
    }

    private static async Task<JsonElement> PostExcelAsync(HttpClient client, string url, byte[] content)
    {
        using var form = new MultipartFormDataContent();
        form.Add(new ByteArrayContent(content), "file", "import.xlsx");
        using var response = await client.PostAsync(url, form);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadDataAsync(response);
    }

    private static async Task<JsonElement> ReadDataAsync(HttpResponseMessage response)
    {
        var raw = await response.Content.ReadAsStringAsync();
        var payload = JsonElement.Parse(raw);
        Assert.Equal(200, payload.GetProperty("code").GetInt32());
        return payload.GetProperty("data");
    }

    private static void AssertPreview(JsonElement preview, int totalRows, int validRows, int errorCount)
    {
        Assert.Equal(totalRows, preview.GetProperty("totalRows").GetInt32());
        Assert.Equal(validRows, preview.GetProperty("validRows").GetInt32());
        Assert.Equal(errorCount, preview.GetProperty("errorCount").GetInt32());
    }

    private static List<string> ReadErrorCodes(JsonElement payload)
        => payload.GetProperty("errors")
            .EnumerateArray()
            .Select(item => item.GetProperty("code").GetString() ?? string.Empty)
            .ToList();

    private static string NewSuffix() => Guid.NewGuid().ToString("N")[..8];

    /// <summary>生成与导入适配器同口径的 xlsx：首行为表头，数据从第二行开始。</summary>
    private static byte[] BuildWorkbook(string[] headers, IReadOnlyList<IReadOnlyList<object?>> rows)
    {
        using var stream = new MemoryStream();
        using var workbook = new XSSFWorkbook();
        var sheet = workbook.CreateSheet("分类数据");

        var headerRow = sheet.CreateRow(0);
        for (var index = 0; index < headers.Length; index++)
        {
            headerRow.CreateCell(index).SetCellValue(headers[index]);
        }

        for (var rowIndex = 0; rowIndex < rows.Count; rowIndex++)
        {
            var row = sheet.CreateRow(rowIndex + 1);
            for (var columnIndex = 0; columnIndex < rows[rowIndex].Count; columnIndex++)
            {
                var cell = row.CreateCell(columnIndex);
                switch (rows[rowIndex][columnIndex])
                {
                    case string text:
                        cell.SetCellValue(text);
                        break;
                    case int number:
                        cell.SetCellValue(number);
                        break;
                }
            }
        }

        workbook.Write(stream);
        return stream.ToArray();
    }

    private static ISheet ReadSheet(byte[] content)
    {
        using var stream = new MemoryStream(content);
        return WorkbookFactory.Create(stream).GetSheetAt(0);
    }

    private static List<string> ReadColumn0(ISheet sheet)
    {
        var values = new List<string>();
        for (var rowIndex = 1; rowIndex <= sheet.LastRowNum; rowIndex++)
        {
            var value = sheet.GetRow(rowIndex)?.GetCell(0)?.ToString();
            if (!string.IsNullOrEmpty(value))
            {
                values.Add(value);
            }
        }

        return values;
    }
}
