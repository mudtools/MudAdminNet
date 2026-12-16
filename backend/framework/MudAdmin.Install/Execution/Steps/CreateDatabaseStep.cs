namespace MudAdmin.Install;

/// <summary>创建数据库：目标库不存在且勾选自动创建时按方言建库。</summary>
public sealed class CreateDatabaseStep(InstallDatabaseProvisioner provisioner) : IInstallStep
{
    public string Key => InstallSteps.Database;

    public bool ForceRunOnRetry => false;

    /// <inheritdoc />
    public async Task<string> ExecuteAsync(InstallRunContext context, CancellationToken cancellationToken)
    {
        await provisioner.EnsureDatabaseAsync(context.Spec.Database, cancellationToken);
        return context.Spec.Database.AutoCreate
            ? "数据库已就绪（不存在时已自动创建）"
            : "数据库已存在";
    }
}
