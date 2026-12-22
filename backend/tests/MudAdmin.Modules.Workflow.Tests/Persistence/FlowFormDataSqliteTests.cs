using System.Globalization;

using FreeSql;
using MudAdmin.Persistence.FreeSql.Persistence;

using Microsoft.Extensions.Logging.Abstractions;

using MudAdmin.Seeding;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Persistence;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>
/// 单据投影（flow_form_data）结构门禁（Sqlite 临时库）：
/// CodeFirst 按显式映射建表；uk_flow_form_data_instance 拦截同实例重复单据；不设 status 列。
/// </summary>
public sealed class FlowFormDataSqliteTests : IAsyncLifetime
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_wf_form_data_{Guid.NewGuid():N}.db");
    private IFreeSql _fsql = null!;

private static readonly Task<string> SchemaTemplateTask =
SqliteSchemaTemplate.GetAsync(
"flow_form_data",
fsql =>
{
new WorkflowEntityMappings().Apply(fsql);
fsql.CodeFirst.SyncStructure<FlowFormData>();
fsql.CodeFirst.SyncStructure<FlowTaskWriteReceipt>();
fsql.CodeFirst.SyncStructure<FlowStartWriteReceipt>();
// 与启动安装器同一清单：验证 uk_flow_form_data_instance 已登记且可安装
return UniqueIndexInstaller.InstallAsync(fsql, NullLogger.Instance, CancellationToken.None);
});

public async Task InitializeAsync()
{
File.Copy(await SchemaTemplateTask, _dbPath, overwrite: true);
_fsql = new FreeSqlBuilder()
.UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
.Build();
new WorkflowEntityMappings().Apply(_fsql);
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

    private static FlowFormData NewData(long id, long instanceId = 1001) => new()
    {
        Id = id,
        FormId = 9001,
        FormVersionId = 7001,
        DefinitionId = 100,
        InstanceId = instanceId,
        BusinessId = $"leave-{id}",
        BusinessTitle = "张三的请假",
        Data = "{\"days\":1}"
    };

    [Fact]
    public void 映射建表_生成唯一索引且不设状态列()
    {
        var tableCount = Convert.ToInt32(_fsql.Ado.ExecuteScalar(
            "SELECT COUNT(1) FROM sqlite_master WHERE type = 'table' AND name = 'flow_form_data'"),
            CultureInfo.InvariantCulture);
        Assert.Equal(1, tableCount);

        var uniqueIndex = Convert.ToInt32(_fsql.Ado.ExecuteScalar(
            "SELECT COUNT(1) FROM sqlite_master WHERE type = 'index' AND name = 'uk_flow_form_data_instance'"),
            CultureInfo.InvariantCulture);
        Assert.Equal(1, uniqueIndex);

        // 状态是实例的真源（join 派生），单据表不得再冗余一份
        var statusColumn = Convert.ToInt32(_fsql.Ado.ExecuteScalar(
            "SELECT COUNT(1) FROM pragma_table_info('flow_form_data') WHERE name = 'status'"),
            CultureInfo.InvariantCulture);
        Assert.Equal(0, statusColumn);
    }

    [Fact]
    public async Task 同实例更新_同步业务信息并保留固化表单版本()
    {
        await _fsql.Insert(NewData(1)).ExecuteAffrowsAsync();
        var updated = NewData(2);
        updated.DefinitionId = 101;
        updated.BusinessId = "leave-updated";
        updated.BusinessTitle = "李四的请假";
        updated.FormId = 9002;
        updated.FormVersionId = 7002;
        updated.Data = "{\"days\":2}";
        var repository = new FlowFormDataRepository(_fsql, TimeProvider.System);

        await repository.UpsertAsync(updated);

        var row = Assert.Single(await _fsql.Select<FlowFormData>().ToListAsync());
        Assert.Equal(101, row.DefinitionId);
        Assert.Equal("leave-updated", row.BusinessId);
        Assert.Equal("李四的请假", row.BusinessTitle);
        Assert.Equal(9001, row.FormId);
        Assert.Equal(7001, row.FormVersionId);
        Assert.Equal("{\"days\":2}", row.Data);
    }

    [Fact]
    public async Task 同一实例只能有一张单据()
    {
        await _fsql.Insert(NewData(1)).ExecuteAffrowsAsync();

        await Assert.ThrowsAnyAsync<Exception>(() => _fsql.Insert(NewData(2)).ExecuteAffrowsAsync());
        Assert.Equal(1, await _fsql.Select<FlowFormData>().CountAsync());
    }
}
