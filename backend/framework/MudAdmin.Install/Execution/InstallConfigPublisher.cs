using System.Text;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Install;

/// <summary>
/// 配置发布：把本次安装的数据库/缓存/向量连接写入部署配置，按需生成部署密钥并触发热加载。
/// 托管模式与"复用部署配置"不写文件；写文件前的加密数据防线见 <see cref="InstallDatabaseProvisioner.HasEncryptedData"/>。
/// </summary>
public sealed partial class InstallConfigPublisher(IOptions<InstallOptions> options, IConfiguration configuration,
    IRuntimeConfigurationReloader reloader, InstallDatabaseProvisioner provisioner, InstallSpecNormalizer normalizer,
    ILogger<InstallConfigPublisher> logger)
{
    /// <summary>
    /// 发布运行配置：复用部署配置时直接返回；否则写文件（含密钥供给）→ 热加载。
    /// 返回本次是否生成密钥、向量是否变化、热加载是否成功与面向客户的中文摘要。
    /// </summary>
    public async Task<InstallPublishResult> PublishAsync(InstallSpec spec, bool useCurrentConfig,
        CancellationToken cancellationToken)
    {
        if (useCurrentConfig)
        {
            return new InstallPublishResult(false, false, true,
                "连接配置来自部署配置（appsettings.json / 环境变量），未修改；无需重启即可登录");
        }

        // 向量配置相对运行期当前值是否变化：必须在写文件与热加载之前取样，否则读到的已是新值
        var vectorChanged = normalizer.VectorStoreChanged(spec.VectorStore);
        var secretsProvisioned = await WriteConfigFileAsync(spec, cancellationToken);
        var result = await reloader.ReloadAsync(cancellationToken);
        // 缓存订阅处理器重放失败不等于连接失败：连接已切换时提示自愈，避免把可恢复状态说成需重启
        var summary = result.Success
            ? "运行配置已写入并已热加载生效（数据库与缓存连接无需重启）"
            : result.CacheReady && !result.CacheHandlersReady
                ? $"运行配置已写入，缓存连接已切换但订阅尚未重建（{result.Failure}）；系统会自动重试补齐订阅，如持续降级需重启服务"
                : $"运行配置已写入，但热加载未生效（{result.Failure}），需重启服务";
        return new InstallPublishResult(secretsProvisioned, vectorChanged, result.Success, summary);
    }

    /// <summary>
    /// 增量写入部署配置：覆盖 FreeSql / Redis / Ai:VectorStore 三节，其余键原样保留；
    /// 全新安装时自动生成部署密钥。现有文件无法解析时拒绝写入并保留原文件。
    /// </summary>
    private async Task<bool> WriteConfigFileAsync(InstallSpec spec, CancellationToken cancellationToken)
    {
        var path = options.Value.ConfigFile;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        var existingJson = File.Exists(path) ? await File.ReadAllTextAsync(path, cancellationToken) : null;
        var existing = InstallConfigWriter.ReadExisting(existingJson);

        var overrides = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["freeSql"] = new Dictionary<string, object?>
            {
                ["provider"] = spec.Database.Provider,
                ["connectionString"] = InstallConnectionString.BuildDatabaseConnectionString(spec.Database,
                    includeDatabase: true),
                ["slaveConnectionString"] = null,
                // 显式写入开关，避免"只填从库串却忘了开开关"导致读写分离静默不生效（自检也会告警）
                ["slaveEnabled"] = false,
                ["autoSyncStructure"] = true
            },
            ["redis"] = new Dictionary<string, object?>
            {
                ["configuration"] = InstallConnectionString.BuildRedisConfiguration(spec.Redis),
                ["database"] = spec.Redis.Database
            },
            // 向量存储同节写入：DeepMerge 只覆盖下列键，保留运维添加的 CollectionPrefix / Rag 调优键
            ["ai"] = new Dictionary<string, object?>
            {
                ["vectorStore"] = new Dictionary<string, object?>
                {
                    ["provider"] = spec.VectorStore.Provider,
                    ["pgVectorConnectionString"] = spec.VectorStore.PgVectorConnectionString,
                    ["qdrantEndpoint"] = spec.VectorStore.QdrantEndpoint,
                    ["qdrantApiKey"] = spec.VectorStore.QdrantApiKey ?? string.Empty
                }
            }
        };

        var secretsProvisioned = ProvisionInstallSecrets(existing, overrides, spec);
        var content = InstallConfigWriter.Merge(existingJson, overrides);

        // 原子替换：先写临时文件再 Move，避免写入中断留下半个配置文件
        var temp = path + ".tmp";
        await File.WriteAllTextAsync(temp, content, Encoding.UTF8, cancellationToken);
        File.Move(temp, path, overwrite: true);
        if (secretsProvisioned)
        {
            Log.LogSecretsProvisioned(logger, path);
        }

        return secretsProvisioned;
    }

    /// <summary>
    /// 部署密钥自动供给：部署配置已有 → 沿用既有值；运行配置已提供 → 不落盘由部署托管；两者皆无 → 随机生成并写入。
    /// </summary>
    private bool ProvisionInstallSecrets(IReadOnlyDictionary<string, object?> existing,
        Dictionary<string, object?> overrides, InstallSpec spec)
    {
        var signingKey = InstallSecretProvisioner.ResolveSigningKey(
            InstallSecretProvisioner.TryGetString(existing, "jwt", "issuerSigningKey"),
            configuration.GetValue<string>("Jwt:IssuerSigningKey"));
        var encryptionPassword = InstallSecretProvisioner.ResolveEncryptionPassword(
            InstallSecretProvisioner.TryGetString(existing, "encryption", "password"),
            configuration.GetValue<string>("Encryption:Password"));

        // 字段加密口令是数据绑定密钥：只有本次确定"新生成"时才需要既有加密数据防线
        if (encryptionPassword is not null)
        {
            EnsureNoExistingEncryptedData(spec);
            overrides["encryption"] = new Dictionary<string, object?> { ["password"] = encryptionPassword };
        }

        if (signingKey is not null)
        {
            overrides["jwt"] = new Dictionary<string, object?> { ["issuerSigningKey"] = signingKey };
        }

        return signingKey is not null || encryptionPassword is not null;
    }

    /// <summary>
    /// 加密数据防线：库中已有字段加密数据而部署配置缺少口令时，重新生成会使密文永久不可解密，拒绝写入。
    /// 以 sys_ai_model.api_key 作为加密数据存在的代理信号（安装种子不含 AI 模型密钥，信号可靠）。
    /// </summary>
    private void EnsureNoExistingEncryptedData(InstallSpec spec)
    {
        if (!provisioner.HasEncryptedData(spec.Database))
        {
            return;
        }

        throw new ServiceException(
            "检测到数据库中已存在字段加密数据（sys_ai_model.api_key），但部署配置缺少字段加密口令。" +
            "重新生成口令会导致这些数据无法解密，已中止配置写入；请恢复原 appsettings.Install.json，" +
            "或在部署配置中手工注入原 Encryption:Password 后重试安装。");
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "已为本次安装生成部署密钥，请务必备份配置文件：{Path}")]
        public static partial void LogSecretsProvisioned(ILogger logger, string path);
    }
}
