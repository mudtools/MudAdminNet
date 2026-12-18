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
    /// <summary>
    /// 模板库（含全部表结构）进程内只建一次：xUnit 每个用例都会新建本类型实例，
    /// 若逐用例建表，N 个用例就重复 N 次 SQLite DDL。复制二进制文件换取用例间数据隔离。
    /// </summary>
    private static readonly Lazy<string> TemplatePath = new(CreateTemplateDatabase);

    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_document_{Guid.NewGuid():N}.db");

    public IFreeSql Fsql { get; private set; } = null!;

    public Task InitializeAsync()
    {
        File.Copy(TemplatePath.Value, _dbPath, overwrite: true);
        Fsql = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
            .UseAutoSyncStructure(false)
            .Build();
        // 与生产 FreeSqlConfigurator 一致：注册 del_flag 全局过滤器，避免测试掩盖回收站等逻辑删除场景的缺陷。
        Fsql.GlobalFilter.Apply<LogicalDeleteEntity>("DelFlag", a => a.DelFlag == "0");
        new DocumentLibraryEntityMappings().Apply(Fsql);
        ApplySystemEntityMappings(Fsql);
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

    private static void ApplySystemEntityMappings(IFreeSql fsql)
    {
        new SystemIdentityEntityMappings().Configure(fsql);
        new SystemBusinessEntityMappings().Configure(fsql);
        new SystemAiEntityMappings().Configure(fsql);
        new SystemAuditEntityMappings().Configure(fsql);
        new SystemToolStorageEntityMappings().Configure(fsql);
    }

    private static string CreateTemplateDatabase()
    {
        var path = Path.Combine(Path.GetTempPath(), $"mudadmin_document_template_{Guid.NewGuid():N}.db");
        AppDomain.CurrentDomain.ProcessExit += (_, _) => DeleteQuietly(path);

        using var template = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, $"Data Source={path}")
            .UseAutoSyncStructure(false)
            .Build();
        template.GlobalFilter.Apply<LogicalDeleteEntity>("DelFlag", a => a.DelFlag == "0");
        new DocumentLibraryEntityMappings().Apply(template);
        ApplySystemEntityMappings(template);
        template.CodeFirst.SyncStructure<Document>();
        template.CodeFirst.SyncStructure<DocumentCategory>();
        template.CodeFirst.SyncStructure<DocumentTag>();
        template.CodeFirst.SyncStructure<DocumentTagBinding>();
        template.CodeFirst.SyncStructure<ResourceGrant>();
        template.CodeFirst.SyncStructure<DocumentShare>();
        template.CodeFirst.SyncStructure<DocumentAccessLog>();
        template.CodeFirst.SyncStructure<DocumentFavorite>();
        template.CodeFirst.SyncStructure<SysOss>();
        template.CodeFirst.SyncStructure<SysOssConfig>();

        SqliteConnection.ClearAllPools();
        return path;
    }

    private static void DeleteQuietly(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
            // 退出期清理失败无碍结果
        }
    }
}
