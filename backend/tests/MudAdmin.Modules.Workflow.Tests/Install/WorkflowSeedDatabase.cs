using FreeSql;

using Microsoft.Extensions.Options;

using MudAdmin.Infrastructure.Abstractions.Install;
using MudAdmin.Infrastructure.Abstractions.Persistence.ResourceAuthorization;
using MudAdmin.Infrastructure.Install;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Install;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Platform.Serialization.Encryption;
using MudAdmin.SharedKernel.Attributes;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.Workflow.Tests.Install;

/// <summary>
/// 工作流安装/演示种子用的一次性 sqlite 库：按种子实际写入的表建结构，用完删文件。
/// 只建被种子覆盖的实体，避免把全量工作流表拖进单测。
/// </summary>
internal sealed class WorkflowSeedDatabase : IDisposable
{
    /// <summary>
    /// 与 <see cref="FlowEngineSqliteTests"/> 相同的测试密钥：种子会写 flow_trigger/flow_connector，
    /// 这两张表带 [EncryptField] 列，本库必须挂与生产一致的加密 AOP；
    /// 否则同进程内引擎用例的读取解密会失效（FreeSql 按实体类型复用元数据）。
    /// </summary>
    private const string TestEncryptionPassword = "0123456789abcdef";

    private readonly string databasePath;

    internal WorkflowSeedDatabase()
    {
        databasePath = Path.Combine(Path.GetTempPath(), $"mudadmin-wf-seed-{Guid.NewGuid():N}.db");
        Fsql = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, $"Data Source={databasePath}")
            .UseAutoSyncStructure(false)
            .Build();
        Fsql.ConfigureEntityMappings(
            typeof(MudAdmin.Persistence.FreeSql.Persistence.EntityMappings.SystemEntityMappings).Assembly,
            typeof(WorkflowInstallSeedContributor).Assembly);
        Fsql.GlobalFilter.Apply<LogicalDeleteEntity>("DelFlag", entity => entity.DelFlag == "0");
        EncryptFieldAop.Register(Fsql, new EncryptorManager(Options.Create(new EncryptionOptions
        {
            Enabled = true,
            Algorithm = EncryptAlgorithm.Aes,
            Password = TestEncryptionPassword
        })));
        Fsql.CodeFirst.SyncStructure(
            typeof(FlowDefinition), typeof(FlowNode), typeof(FlowSkip),
            typeof(FlowFormCategory), typeof(FlowForm), typeof(FlowFormVersionRecord), typeof(FlowFormData),
            typeof(FlowInstance), typeof(FlowHisTask), typeof(FlowCc),
            typeof(FlowTrigger), typeof(FlowConnector), typeof(TestLeave),
            typeof(ResourceGrant));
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
