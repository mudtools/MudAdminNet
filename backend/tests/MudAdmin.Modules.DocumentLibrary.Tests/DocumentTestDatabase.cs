using FreeSql;
using MudAdmin.Persistence.FreeSql.Persistence;
using Microsoft.Data.Sqlite;

using MudAdmin.Domain.System;
using MudAdmin.Infrastructure.Abstractions.Persistence.ResourceAuthorization;
using MudAdmin.Modules.DocumentLibrary.Domain;
using MudAdmin.Modules.DocumentLibrary.Persistence;
using MudAdmin.Persistence.FreeSql.Persistence.EntityMappings;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Modules.DocumentLibrary.Tests;

/// <summary>真实 SQLite 映射与临时文件库；所有主键由测试显式赋值，避免依赖全局 ID 初始化。</summary>
public sealed class DocumentTestDatabase : IAsyncLifetime
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_document_{Guid.NewGuid():N}.db");

    public IFreeSql Fsql { get; private set; } = null!;

    public Task InitializeAsync()
    {
        Fsql = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
            .UseAutoSyncStructure(false)
            .Build();
        // 与生产 FreeSqlConfigurator 一致：注册 del_flag 全局过滤器，避免测试掩盖回收站等逻辑删除场景的缺陷。
        Fsql.GlobalFilter.Apply<LogicalDeleteEntity>("DelFlag", a => a.DelFlag == "0");
        new DocumentLibraryEntityMappings().Apply(Fsql);
        new SystemEntityMappings().Configure(Fsql);
        Fsql.CodeFirst.SyncStructure<Document>();
        Fsql.CodeFirst.SyncStructure<DocumentCategory>();
        Fsql.CodeFirst.SyncStructure<DocumentTag>();
        Fsql.CodeFirst.SyncStructure<DocumentTagBinding>();
        Fsql.CodeFirst.SyncStructure<ResourceGrant>();
        Fsql.CodeFirst.SyncStructure<DocumentShare>();
        Fsql.CodeFirst.SyncStructure<DocumentAccessLog>();
        Fsql.CodeFirst.SyncStructure<DocumentFavorite>();
        Fsql.CodeFirst.SyncStructure<SysOss>();
        Fsql.CodeFirst.SyncStructure<SysOssConfig>();
        return Task.CompletedTask;
    }

    public Task DisposeAsync()
    {
        Fsql.Dispose();
        SqliteConnection.ClearAllPools();
        if (File.Exists(_dbPath))
        {
            File.Delete(_dbPath);
        }
        return Task.CompletedTask;
    }
}
