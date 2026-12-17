namespace MudAdmin.Install;

/// <summary>创建超级管理员：写入账号/角色/岗位关联，并按开关创建演示账号。</summary>
public sealed class SeedAdminStep(InstallDataSeeder seeder) : IInstallStep
{
    public string Key => InstallSteps.Admin;

    public bool ForceRunOnRetry => false;

    /// <inheritdoc />
    public async Task<string> ExecuteAsync(InstallRunContext context, CancellationToken cancellationToken)
    {
        using var fsql = seeder.OpenInstallDatabase(context.Spec);
        return await seeder.SeedAdminAsync(fsql, context.Spec.Admin, context.Spec.DemoData, cancellationToken);
    }
}
