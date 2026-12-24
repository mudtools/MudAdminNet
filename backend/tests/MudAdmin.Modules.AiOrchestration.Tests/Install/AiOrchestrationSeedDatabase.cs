using FreeSql;

using MudAdmin.Infrastructure.Abstractions.Install;
using MudAdmin.Modules.AiOrchestration.Domain;
using MudAdmin.Modules.AiOrchestration.Persistence;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Seeding;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Modules.AiOrchestration.Tests.Install;

/// <summary>
/// 模板种子用的一次性 sqlite 库：只装配 sys_ai_agent_template，用完删文件。
/// 该表没有加密列，无需挂加密 AOP。
/// </summary>
internal sealed class AiOrchestrationSeedDatabase : IDisposable
{
    private readonly string databasePath;

    internal AiOrchestrationSeedDatabase()
    {
        databasePath = Path.Combine(Path.GetTempPath(), $"mudadmin-aio-seed-{Guid.NewGuid():N}.db");
        Fsql = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, $"Data Source={databasePath}")
            .UseAutoSyncStructure(false)
            .Build();
        new AiOrchestrationEntityMappings().Apply(Fsql);
        Fsql.GlobalFilter.Apply<LogicalDeleteEntity>("DelFlag", entity => entity.DelFlag == "0");
        Fsql.CodeFirst.SyncStructure(typeof(SysAiAgentTemplate));
        Seed = new FreeSqlSeedDataAccess(Fsql);
    }

    internal IFreeSql Fsql { get; }

    internal ISeedDataAccess Seed { get; }

    public void Dispose()
    {
        Fsql.Dispose();
        try
        {
            File.Delete(databasePath);
        }
        catch (IOException)
        {
        }
    }
}
