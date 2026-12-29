namespace MudAdmin.Modules.AiOrchestration;

/// <summary>
/// 编排引擎部署级配置（<c>Ai:Orchestration</c>）。全部为决策项，登记于 <c>backend/config.manifest.json</c>；
/// 与既有选项同口径，以 <see cref="GetValidationError"/> 供启动期 ValidateOnStart 校验。
/// </summary>
public sealed class AiOrchestrationOptions
{
    /// <summary>配置节名。</summary>
    public const string SectionName = "Ai:Orchestration";

    /// <summary>graph 模式总闸：关闭时已发布 graph 智能体不可用（运行期回绝，不清库）。</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>单次执行节点数上限（含重跑）；越限收敛为 NeedsAttention。</summary>
    public int MaxNodesPerRun { get; set; } = 100;

    /// <summary>同一时刻并发执行的节点数上限；1 表示纯顺序（确定性最好）。</summary>
    public int MaxConcurrentNodes { get; set; } = 1;

    /// <summary>Loop 宏安全上限（禁改接线项口径）：防止病态图无限循环。</summary>
    public int MaxLoopIterations { get; set; } = 1024;

    /// <summary>单节点墙钟超时（秒）；0 表示不额外限制。</summary>
    public int NodeTimeoutSeconds { get; set; } = 300;

    /// <summary>整场运行墙钟预算（秒）；越限收敛为 NeedsAttention。0 表示不限制。</summary>
    public int MaxWallClockSeconds { get; set; } = 300;

    /// <summary>整场运行 token 预算（输入+输出累计）；越限收敛为 NeedsAttention。0 表示不限制。</summary>
    public int MaxTokensPerRun { get; set; }

    /// <summary>
    /// 运行租约时长（秒）：单飞与超时归位的共同时间基。
    /// 检查点边界自动续租；过期后允许其他执行体回收。必须大于单节点超时，避免长节点执行被误判接管。
    /// </summary>
    public int LeaseSeconds { get; set; } = 600;

    /// <summary>校验必填与非负区间；启动期 ValidateOnStart 调用。</summary>
    public string? GetValidationError()
    {
        if (MaxNodesPerRun is <= 0 or > 100_000)
        {
            return $"{SectionName}:MaxNodesPerRun 必须在 1~100000 之间";
        }
        if (MaxConcurrentNodes is <= 0 or > 32)
        {
            return $"{SectionName}:MaxConcurrentNodes 必须在 1~32 之间";
        }
        if (MaxLoopIterations is <= 0 or > 100_000)
        {
            return $"{SectionName}:MaxLoopIterations 必须在 1~100000 之间";
        }
        if (NodeTimeoutSeconds < 0)
        {
            return $"{SectionName}:NodeTimeoutSeconds 不能为负";
        }

        if (MaxWallClockSeconds < 0 || MaxTokensPerRun < 0)
        {
            return $"{SectionName}:MaxWallClockSeconds/MaxTokensPerRun 不能为负";
        }

        if (LeaseSeconds is <= 0 or > 3600)
        {
            return $"{SectionName}:LeaseSeconds 必须在 1~3600 之间";
        }

        // 租约必须长于单节点墙钟超时：执行期间只在检查点边界续租，短于节点超时的租约会把仍在执行的长节点误判为失联
        if (NodeTimeoutSeconds > 0 && LeaseSeconds <= NodeTimeoutSeconds)
        {
            return $"{SectionName}:LeaseSeconds 必须大于 NodeTimeoutSeconds（当前 {LeaseSeconds} ≤ {NodeTimeoutSeconds}）";
        }

        return null;
    }
}
