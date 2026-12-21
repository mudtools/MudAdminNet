namespace MudAdmin.SharedKernel.Constants;

/// <summary>调度日志类型（sys_job_log.log_type）</summary>
public static class JobLogTypes
{
    /// <summary>执行终态（MudAdminJob 成功/失败/取消）</summary>
    public const string Execution = "execution";

    /// <summary>错过触发的补偿留痕（JobAuditTriggerListener）</summary>
    public const string Misfire = "misfire";
}
