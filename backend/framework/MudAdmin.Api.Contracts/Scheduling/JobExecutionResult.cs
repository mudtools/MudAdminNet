using MudAdmin.Api.Contracts.Scheduling;
namespace MudAdmin.Api.Contracts.Scheduling;

/// <summary>
/// 调度执行结果（对齐源端 SnailJob ExecuteResult.success/failure）。
/// Job 基类将其记录到日志与执行明细，管理 API 可查询最近结果。
/// 注：位置参数命名 IsSuccess 以规避与静态工厂 Success/Failure 的同名冲突（CS0102）。
/// </summary>
public sealed record JobExecutionResult(bool IsSuccess, string? Message)
{
    public static JobExecutionResult Success(string? message = null) => new(true, message ?? "成功");

    public static JobExecutionResult Failure(string message) => new(false, message);

    public static JobExecutionResult FromException(Exception ex)
        => new(false, $"{ex.GetType().Name}: {ex.Message}");
}