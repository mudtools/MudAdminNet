using FreeSql;
using Microsoft.Data.Sqlite;
using MudAdmin.Modules.Workflow.Application.Forms;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.ReadModels;
using System.Text.Json;

namespace MudAdmin.Modules.Workflow.Tests;

public sealed class MobileTaskProjectionTests : IAsyncLifetime
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_mobile_{Guid.NewGuid():N}.db");
    private IFreeSql _fsql = null!;

    public Task InitializeAsync()
    {
        _fsql = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
            .Build();
        _fsql.Ado.ExecuteNonQuery("""
            create table sys_oss (
                oss_id integer primary key,
                file_name text,
                original_name text,
                url text
            )
            """);
        return Task.CompletedTask;
    }

    public Task DisposeAsync()
    {
        _fsql.Dispose();
        SqliteConnection.ClearAllPools();
        File.Delete(_dbPath);
        return Task.CompletedTask;
    }

    [Fact]
    public async Task 移动投影剔除节点与联动隐藏字段且附件仅取可见规范数据()
    {
        _fsql.Ado.ExecuteNonQuery("""
            insert into sys_oss (oss_id, file_name, original_name, url) values
            (11, 'stored.pdf', '正式附件.pdf', '/oss/stored.pdf'),
            (12, 'secret.pdf', '隐藏附件.pdf', '/oss/secret.pdf')
            """);
        const string formContent = """
        {
          "rule": [
            { "type": "input", "field": "visible", "title": "可见字段" },
            { "type": "input", "field": "staticSecret", "title": "静态隐藏" },
            {
              "type": "select", "field": "mode", "title": "模式",
              "control": [
                { "condition": "==", "value": "secret", "method": "display", "rule": ["dynamicSecret"] }
              ]
            },
            { "type": "input", "field": "dynamicSecret", "title": "动态隐藏" },
            { "type": "upload", "field": "files", "title": "附件" },
            { "type": "upload", "field": "hiddenFile", "title": "隐藏附件" }
          ]
        }
        """;
        var node = new FlowNode
        {
            Ext = JsonSerializer.Serialize(new[]
            {
                new
                {
                    code = WorkflowFormFieldPermissionConfig.ExtCode,
                    value = "{\"staticSecret\":\"hidden\",\"hiddenFile\":\"hidden\"}"
                }
            })
        };
        var variable = """
        {
          "formData": {
            "visible": "ok",
            "staticSecret": "static-value",
            "mode": "public",
            "dynamicSecret": "dynamic-value",
            "files": [{ "ossId": 11, "name": "伪造附件.pdf", "url": "/untrusted" }],
            "hiddenFile": [{ "ossId": 12, "name": "隐藏附件.pdf", "url": "/oss/secret.pdf" }]
          }
        }
        """;

        var (_, values, permissions, attachments) = await MobileTaskProjection.BuildAsync(
            _fsql, variable, formContent, "移动表单", node, default);

        Assert.False(values.ContainsKey("staticSecret"));
        Assert.False(values.ContainsKey("dynamicSecret"));
        Assert.False(values.ContainsKey("hiddenFile"));
        Assert.Equal(WorkflowFormFieldPermissionConfig.Hidden, permissions["staticSecret"]);
        Assert.Equal(WorkflowFormFieldPermissionConfig.Hidden, permissions["动态隐藏"]);
        Assert.Equal(WorkflowFormFieldPermissionConfig.Readonly, permissions["visible"]);
        var attachment = Assert.Single(attachments);
        Assert.Equal("11", attachment.Id);
        Assert.Equal("正式附件.pdf", attachment.Name);
        Assert.Equal("/oss/stored.pdf", attachment.Url);
    }

    [Fact]
    public async Task 联动条件不匹配时字段保持只读可见()
    {
        const string formContent = """
        {
          "rule": [
            {
              "type": "select", "field": "mode", "title": "模式",
              "control": [
                { "condition": "==", "value": "secret", "method": "display", "rule": ["detail"] }
              ]
            },
            { "type": "input", "field": "detail", "title": "明细" }
          ]
        }
        """;

        var (sections, values, permissions, attachments) = await MobileTaskProjection.BuildAsync(
            _fsql, "{\"formData\":{\"mode\":\"secret\",\"detail\":\"可查看\"}}", formContent,
            "移动表单", null, default);

        Assert.Equal(WorkflowFormFieldPermissionConfig.Readonly, permissions["detail"]);
        Assert.True(values.ContainsKey("detail"));
        Assert.Equal("可查看", Assert.IsType<JsonElement>(values["detail"]).GetString());
        Assert.Single(sections);
        Assert.Empty(attachments);
    }
}