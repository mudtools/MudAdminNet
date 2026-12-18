using FreeSql;

using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Application.System;
using MudAdmin.Domain.System;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Persistence.FreeSql.ReadModels.System;

namespace MudAdmin.UnitTests.SystemManagement.Config;

/// <summary>
/// 字典查询读模型测试（Sqlite 临时库）：字典类型列表/详情需回填各类型的数据条数，
/// 且分页场景只统计当前页类型，避免逐行查询与全表聚合。
/// </summary>
public sealed class SysDictQueryHandlerTests
{
    [Fact]
    public async Task 字典类型分页与详情应回填数据条数()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"mud-dict-count-{Guid.NewGuid():N}.db");
        var fsql = new FreeSqlBuilder().UseConnectionString(DataType.Sqlite, $"Data Source={dbPath}").Build();
        try
        {
            fsql.ConfigureCoreEntityMappings();
            fsql.CodeFirst.SyncStructure<SysDictType>();
            fsql.CodeFirst.SyncStructure<SysDictData>();

            var now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            await fsql.Insert(new[]
            {
                new SysDictType { DictId = 1, DictName = "用户性别", DictType = "sys_user_gender", CreateTime = now },
                new SysDictType { DictId = 2, DictName = "空字典", DictType = "sys_empty_type", CreateTime = now },
                new SysDictType { DictId = 3, DictName = "通知状态", DictType = "sys_notice_status", CreateTime = now }
            }).ExecuteAffrowsAsync();
            await fsql.Insert(new[]
            {
                new SysDictData { DictCode = 11, DictSort = 1, DictLabel = "男", DictValue = "0", DictType = "sys_user_gender" },
                new SysDictData { DictCode = 12, DictSort = 2, DictLabel = "女", DictValue = "1", DictType = "sys_user_gender" },
                new SysDictData { DictCode = 13, DictSort = 1, DictLabel = "正常", DictValue = "0", DictType = "sys_notice_status" }
            }).ExecuteAffrowsAsync();

            var pageHandler = new GetSysDictTypePageQueryHandler(fsql);
            var firstPage = await pageHandler.Handle(
                new GetSysDictTypePageQuery(new PageQuery { PageNum = 1, PageSize = 10 }, null, null, null),
                CancellationToken.None);

            Assert.Equal(3, firstPage.Total);
            Assert.Equal(2, firstPage.Rows.Single(row => row.DictType == "sys_user_gender").DataCount);
            Assert.Equal(0, firstPage.Rows.Single(row => row.DictType == "sys_empty_type").DataCount);
            Assert.Equal(1, firstPage.Rows.Single(row => row.DictType == "sys_notice_status").DataCount);

            var secondPage = await pageHandler.Handle(
                new GetSysDictTypePageQuery(new PageQuery { PageNum = 2, PageSize = 2 }, null, null, null),
                CancellationToken.None);

            var lastRow = Assert.Single(secondPage.Rows, row => row.DictType == "sys_notice_status");
            Assert.Equal(1, lastRow.DataCount);

            var detailHandler = new GetSysDictTypeQueryHandler(fsql);
            var detail = await detailHandler.Handle(new GetSysDictTypeQuery(1), CancellationToken.None);
            Assert.NotNull(detail);
            Assert.Equal(2, detail.DataCount);

            var emptyDetail = await detailHandler.Handle(new GetSysDictTypeQuery(2), CancellationToken.None);
            Assert.NotNull(emptyDetail);
            Assert.Equal(0, emptyDetail.DataCount);
        }
        finally
        {
            fsql.Dispose();
            File.Delete(dbPath);
        }
    }
}
