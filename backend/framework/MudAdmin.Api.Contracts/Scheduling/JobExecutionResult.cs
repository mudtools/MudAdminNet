using MudAdmin.Api.Contracts.Scheduling;
namespace MudAdmin.Api.Contracts.Scheduling;

/// <summary>
/// 调度执行结果（对齐源端 SnailJob ExecuteResult.success/failure）。
/// Job 基类将其记录到日志与执行明细，管理 API 可查询最近结果。
/// <para>
/// <see cref="IsSkipped"/> 表示"本次执行被任务自身判定为无需工作"（如依赖开关关闭、
/// 后端形态不匹配）：结果仍视为成功，但基类不再向 sys_job_log 落库，
/// 避免高频空转任务把调度日志表刷成噪声。
/// </para>
/// 注：位置参数命名 IsSuccess/IsSkipped 以规避与静态工厂 Success/Failure/Skipped 的同名冲突（CS0102）。
/// </summary>
public sealed record JobExecutionResult(bool IsSuccess, string? Message, bool IsSkipped = false)
{
    public static JobExecutionResult Success(string? message = null) => new(true, message ?? "成功");

    public static JobExecutionResult Failure(string message) => new(false, message);

    /// <summary>跳过：任务正常终态但本轮无实际工作，成功且不落调度日志</summary>
    public static JobExecutionResult Skipped(string? message = null) => new(true, message ?? "跳过", true);

    public static JobExecutionResult FromException(Exception ex)
        => new(false, $"{ex.GetType().Name}: {ex.Message}");
}
