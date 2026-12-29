using MudAdmin.Modules.AiOrchestration.Runtime.Eval;

namespace MudAdmin.Modules.AiOrchestration;

/// <summary>
/// 回放/评测部署级配置（<c>Ai:Replay</c>）。登记于 <c>backend/config.manifest.json</c>；
/// 与既有选项同口径，以 <see cref="GetValidationError"/> 供启动期 ValidateOnStart 校验。
/// </summary>
public sealed class AiReplayOptions
{
    /// <summary>配置节名。</summary>
    public const string SectionName = "Ai:Replay";

    /// <summary>回放/评测总闸：关闭时评测批跑拒绝发起（只读回放亦一并收敛）。</summary>
    public bool Enabled { get; set; }

    /// <summary>评测批跑的并发上限（用例 × 策略维度的同时在途执行数）。</summary>
    public int MaxEvalParallel { get; set; } = 2;

    /// <summary>事件回放载荷单字段 UTF-8 字节上限（超出截断并标记 truncated=true）。</summary>
    public int PayloadMaxBytes { get; set; } = 65536;

    /// <summary>图谱收益评测阈值（FR-D.7 收益闸门）：达标才允许默认推荐开启图谱抽取。</summary>
    public AiGraphBenefitOptions GraphBenefit { get; set; } = new();

    /// <summary>校验必填与非负区间；启动期 ValidateOnStart 调用。</summary>
    public string? GetValidationError()
    {
        if (MaxEvalParallel is <= 0 or > 16)
        {
            return $"{SectionName}:MaxEvalParallel 必须在 1~16 之间";
        }

        if (PayloadMaxBytes is < 1024 or > 1048576)
        {
            return $"{SectionName}:PayloadMaxBytes 必须在 1024~1048576 之间";
        }

        return GraphBenefit.GetValidationError();
    }
}
