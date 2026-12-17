namespace MudAdmin.Install;

/// <summary>安装后自检：启动数据同步 + 数据完整性 + 向量/缓存连通性；重试必须强制重跑。</summary>
public sealed class VerifyInstallStep(InstallVerifier verifier) : IInstallStep
{
    public string Key => InstallSteps.Verify;

    public bool ForceRunOnRetry => true;

    /// <inheritdoc />
    public Task<string> ExecuteAsync(InstallRunContext context, CancellationToken cancellationToken)
        => verifier.VerifyAsync(context, cancellationToken);
}
