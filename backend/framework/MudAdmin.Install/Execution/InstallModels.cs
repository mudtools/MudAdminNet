namespace MudAdmin.Install;

/// <summary>一次安装所需的全部配置（数据库 + 向量 + 缓存 + 管理员 + 演示开关）。</summary>
public sealed record InstallSpec(DbSpec Database, VectorStoreSpec VectorStore, RedisSpec Redis, AdminSpec Admin,
    bool DemoData);

/// <summary>
/// 单次后台安装的运行上下文：请求级数据随步骤链传递，不在协作类中保存。
/// 步骤可回写状态与发布结果，由执行编排统一落盘。
/// </summary>
public sealed class InstallRunContext(InstallSpec spec, InstallState state, bool allowExistingTables,
    bool useCurrentConfig, string version, string mode, bool configWritable)
{
    public InstallSpec Spec { get; } = spec;

    public InstallState State { get; } = state;

    /// <summary>仅允许上次已通过目标校验的未完成安装续跑已有表。</summary>
    public bool AllowExistingTables { get; } = allowExistingTables;

    /// <summary>复用部署配置（含托管部署）：不写配置文件。</summary>
    public bool UseCurrentConfig { get; } = useCurrentConfig;

    /// <summary>完成态写入的产品版本。</summary>
    public string Version { get; } = version;

    /// <summary>部署形态（写入报告）。</summary>
    public string Mode { get; } = mode;

    /// <summary>部署配置可写性（写入报告）。</summary>
    public bool ConfigWritable { get; } = configWritable;

    /// <summary>本次是否自动生成了部署密钥（完成页提示备份）。</summary>
    public bool SecretsProvisioned { get; set; }

    /// <summary>向量配置相对运行期当前值是否变化（必须在写文件与热加载之前取样）。</summary>
    public bool VectorChanged { get; set; }

    /// <summary>配置写入后的热加载是否成功（失败只降级为“需重启”）。</summary>
    public bool ReloadOk { get; set; }
}

/// <summary>配置发布结果（供完成态判定重启提示与完成页提示）。</summary>
public sealed record InstallPublishResult(bool SecretsProvisioned, bool VectorChanged, bool ReloadOk,
    string Message);
