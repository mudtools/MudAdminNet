using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Install;

/// <summary>向量存储校验：只检测与连通性验证，不写文件、不做 DDL。</summary>
public sealed class ValidateVectorStoreStep(InstallProbeService probeService) : IInstallStep
{
    public string Key => InstallSteps.VectorStore;

    public bool ForceRunOnRetry => false;

    /// <inheritdoc />
    public async Task<string> ExecuteAsync(InstallRunContext context, CancellationToken cancellationToken)
    {
        var probe = await probeService.ProbeVectorStoreAsync(context.Spec.Database, context.Spec.VectorStore,
            cancellationToken);
        if (probe.Success)
        {
            return $"向量存储 {context.Spec.VectorStore.Provider}：{probe.Message}";
        }

        // PgVector 缺扩展/连不上必须阻断；Qdrant 属可选增强，允许先装完再补服务
        if (string.Equals(context.Spec.VectorStore.Provider, AiVectorStoreOptions.PgVector, StringComparison.Ordinal))
        {
            throw new InstallStepException("vector", probe.Message, probe.Advice);
        }

        return $"向量存储 {context.Spec.VectorStore.Provider}：{probe.Message}（不阻断安装，服务就绪后需重启复验）";
    }
}
