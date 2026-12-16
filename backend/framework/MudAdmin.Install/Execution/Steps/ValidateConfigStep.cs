namespace MudAdmin.Install;

/// <summary>校验配置：管理员账号合法性、数据库与缓存连通性、目标库冲突保护与空表判定。</summary>
public sealed class ValidateConfigStep(InstallProbeService probeService, InstallSpecNormalizer normalizer) : IInstallStep
{
    public string Key => InstallSteps.Validate;

    public bool ForceRunOnRetry => false;

    /// <inheritdoc />
    public async Task<string> ExecuteAsync(InstallRunContext context, CancellationToken cancellationToken)
    {
        var probe = await probeService.ProbeDatabaseAsync(context.Spec.Database, cancellationToken);
        if (!probe.Success)
        {
            throw new InstallStepException(probe.Category ?? "network", probe.Message, probe.Advice);
        }

        if (probe.Installed && !context.AllowExistingTables)
        {
            throw new InstallStepException("conflict", "该数据库已完成安装，不能重复安装",
                "请直接使用已有账号登录；如需重新安装，请由运维使用全新的数据库。");
        }

        var tableNotice = string.Empty;
        if (probe.TableCount > 0 && !context.AllowExistingTables)
        {
            // 连接配置已手工填写时，服务可能先于安装启动并按 CodeFirst 自动同步出空表；
            // 只要现有表全部属于本系统映射，即按"空库初始化"处理，缺失数据由幂等步骤补齐；
            // 出现任何非本系统表仍阻断，避免覆盖他人数据。
            if (!await probeService.OnlyEmptyOwnTablesAsync(context.Spec.Database, cancellationToken))
            {
                throw new InstallStepException("conflict",
                    "目标数据库已存在陌生数据表或业务数据，为避免覆盖现有数据已停止安装",
                    "请使用一个全新的数据库；如确认要使用该数据库，请先由运维备份并清理其中的业务表。");
            }

            tableNotice = $"（检测到本系统自动同步生成的空表 {probe.TableCount} 张，将按缺失补齐初始化）";
        }

        var redis = await probeService.ProbeRedisAsync(context.Spec.Redis, cancellationToken);
        if (!redis.Success)
        {
            throw new InstallStepException(redis.Category ?? "network", redis.Message, redis.Advice);
        }

        InstallRequestMapper.ValidateAdmin(context.Spec.Admin);
        return "配置校验通过" + tableNotice;
    }
}
