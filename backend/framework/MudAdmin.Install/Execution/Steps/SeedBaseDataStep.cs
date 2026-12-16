namespace MudAdmin.Install;

/// <summary>初始化基础数据：组织骨架、声明式模块种子与三端登录客户端。</summary>
public sealed class SeedBaseDataStep(InstallDataSeeder seeder, InstallJournal journal) : IInstallStep
{
    public string Key => InstallSteps.Seed;

    public bool ForceRunOnRetry => false;

    /// <inheritdoc />
    public async Task<string> ExecuteAsync(InstallRunContext context, CancellationToken cancellationToken)
    {
        // 演示种子一旦开始写入就永久保留标记，防止配置指纹重置步骤后误关闭演示开关
        if (context.Spec.DemoData && !context.State.DemoDataSeedStarted)
        {
            context.State.DemoDataSeedStarted = true;
            await journal.SaveStateAsync(context.State, cancellationToken);
        }

        return await seeder.SeedBaseDataAsync(context.State, context.Spec, cancellationToken);
    }
}
