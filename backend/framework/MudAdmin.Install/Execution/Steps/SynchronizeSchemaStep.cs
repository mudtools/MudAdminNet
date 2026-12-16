namespace MudAdmin.Install;

/// <summary>同步数据表结构：CodeFirst 同步业务实体 + 按 Scheduling 配置初始化 QRTZ 调度表。</summary>
public sealed class SynchronizeSchemaStep(InstallDatabaseProvisioner provisioner) : IInstallStep
{
    public string Key => InstallSteps.Schema;

    public bool ForceRunOnRetry => false;

    /// <inheritdoc />
    public Task<string> ExecuteAsync(InstallRunContext context, CancellationToken cancellationToken)
        => provisioner.SynchronizeSchemaAndQuartzAsync(context.Spec.Database, cancellationToken);
}
