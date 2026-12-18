using FreeSql;

using Microsoft.Data.Sqlite;

using MudAdmin.Domain.System;
using MudAdmin.Modules.OrgSync.Domain;
using MudAdmin.Modules.OrgSync.Persistence;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Persistence.FreeSql.Persistence.EntityMappings;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Modules.OrgSync.Tests.Provisioning;

/// <summary>
/// 真实 SQLite 映射与临时文件库：组织同步四表 + 系统组织表（sys_dept / sys_user / sys_user_dept / sys_social）。
/// 模板库进程内只建一次，用例复制独立文件保持数据隔离。
/// </summary>
public sealed class OrgSyncTestDatabase : IAsyncLifetime
{
    private static readonly Lazy<string> TemplatePath = new(CreateTemplateDatabase);

    private readonly string _dbPath =
        Path.Combine(Path.GetTempPath(), $"mudadmin_orgsync_{Guid.NewGuid():N}.db");

    public IFreeSql Fsql { get; private set; } = null!;

    public Task InitializeAsync()
    {
        File.Copy(TemplatePath.Value, _dbPath, overwrite: true);
        Fsql = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
            .UseAutoSyncStructure(false)
            .Build();
        // 与生产一致：逻辑删除全局过滤器 + 雪花主键/审计列 AOP，避免测试走不到真实建号路径
        Fsql.GlobalFilter.Apply<LogicalDeleteEntity>("DelFlag", a => a.DelFlag == "0");
        AuditAop.Register(Fsql, TimeProvider.System);
        ApplySystemEntityMappings(Fsql);
        new OrgSyncEntityMappings().Apply(Fsql);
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

    private static string CreateTemplateDatabase()
    {
        var path = Path.Combine(Path.GetTempPath(), $"mudadmin_orgsync_template_{Guid.NewGuid():N}.db");
        AppDomain.CurrentDomain.ProcessExit += (_, _) => DeleteQuietly(path);

        using var template = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, $"Data Source={path}")
            .UseAutoSyncStructure(false)
            .Build();
        template.GlobalFilter.Apply<LogicalDeleteEntity>("DelFlag", a => a.DelFlag == "0");
        AuditAop.Register(template, TimeProvider.System);
        ApplySystemEntityMappings(template);
        new OrgSyncEntityMappings().Apply(template);

        template.CodeFirst.SyncStructure<SysDept>();
        template.CodeFirst.SyncStructure<SysUser>();
        template.CodeFirst.SyncStructure<SysUserDept>();
        template.CodeFirst.SyncStructure<SysSocial>();
        template.CodeFirst.SyncStructure<OrgSyncSource>();
        template.CodeFirst.SyncStructure<OrgSyncBinding>();
        template.CodeFirst.SyncStructure<OrgSyncRun>();
        template.CodeFirst.SyncStructure<OrgSyncItemLog>();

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
            // 退出期清理失败无碍测试结果
        }
    }

    private static void ApplySystemEntityMappings(IFreeSql fsql)
    {
        new SystemIdentityEntityMappings().Configure(fsql);
        new SystemBusinessEntityMappings().Configure(fsql);
        new SystemAiEntityMappings().Configure(fsql);
        new SystemAuditEntityMappings().Configure(fsql);
        new SystemToolStorageEntityMappings().Configure(fsql);
    }
}
