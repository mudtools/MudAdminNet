namespace MudAdmin.Install;

/// <summary>写入运行配置：连接/向量落盘 + 部署密钥供给 + 热加载；重试必须强制重跑。</summary>
public sealed class PublishConfigStep(InstallConfigPublisher publisher) : IInstallStep
{
    public string Key => InstallSteps.Config;

    public bool ForceRunOnRetry => true;

    /// <inheritdoc />
    public async Task<string> ExecuteAsync(InstallRunContext context, CancellationToken cancellationToken)
    {
        var result = await publisher.PublishAsync(context.Spec, context.UseCurrentConfig, cancellationToken);
        // 结果回写上下文：完成态据此判定重启提示与“请备份配置文件”提示
        context.SecretsProvisioned = result.SecretsProvisioned;
        context.VectorChanged = result.VectorChanged;
        context.ReloadOk = result.ReloadOk;
        return result.Message;
    }
}
