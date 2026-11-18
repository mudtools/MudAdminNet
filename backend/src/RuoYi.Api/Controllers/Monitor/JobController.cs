using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RuoYi.Api.Contracts.Dtos.Monitor;
using RuoYi.Api.Contracts.Scheduling;
using RuoYi.Api.Filters;
using RuoYi.SharedKernel.Domain;

namespace RuoYi.Api.Controllers.Monitor;

/// <summary>
/// Quartz 调度管理控制器（docs §5.7 新增端点，源端无对应 Controller，不破坏既有签名）：
/// 提供执行器枚举 / 手动触发 / 暂停 / 恢复，供运维与测试使用。
/// 管理端宿主（Scheduling:ManageOnly）只操作共享 JobStore（生产 AdoJobStore 集群）中的任务，
/// 不创建触发器；实际调度执行由 JobWorker 承担。
/// 权限点：monitor:job:list / monitor:job:trigger / monitor:job:pause / monitor:job:resume（新增）。
/// </summary>
[ApiController]
[Route("monitor/job")]
[Authorize]
public sealed class JobController(IJobScheduler jobScheduler, IJobExecutorRegistry registry) : ControllerBase
{
    /// <summary>已注册执行器/任务列表（GET /monitor/job/list）</summary>
    [HttpGet("list")]
    [RequirePermission("monitor:job:list")]
    public async Task<R<List<JobInfoVo>>> List(CancellationToken ct)
    {
        var registered = await jobScheduler.GetRegisteredJobsAsync(ct);
        var byName = registered
            .GroupBy(k => k.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().Group, StringComparer.OrdinalIgnoreCase);

        var items = registry.All.Values
            .OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
            .Select(d => new JobInfoVo(
                d.Name,
                byName.GetValueOrDefault(d.Name, d.Group),
                d.Name,
                d.Description,
                d.MaxRetryTimes,
                d.RetryInterval,
                Scheduled: byName.ContainsKey(d.Name)))
            .ToList();
        return R.Ok(items);
    }

    /// <summary>触发某个执行器（POST /monitor/job/trigger，body: { name, jobParams }）</summary>
    [HttpPost("trigger")]
    [RequirePermission("monitor:job:trigger")]
    public async Task<R<object?>> Trigger([FromBody] TriggerJobRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
        {
            return R.Fail("执行器名（name）不能为空");
        }

        try
        {
            await jobScheduler.TriggerAsync(request.Name, request.JobParams, request.WfContext, ct);
            return R.Ok();
        }
        catch (KeyNotFoundException ex)
        {
            return R.Fail(ex.Message);
        }
    }

    /// <summary>暂停指定分组任务（POST /monitor/job/pause，body: { group }）</summary>
    [HttpPost("pause")]
    [RequirePermission("monitor:job:pause")]
    public async Task<R<object?>> Pause([FromBody] JobGroupRequest request, CancellationToken ct)
    {
        await jobScheduler.PauseAsync(request.Group, ct);
        return R.Ok();
    }

    /// <summary>恢复指定分组任务（POST /monitor/job/resume，body: { group }）</summary>
    [HttpPost("resume")]
    [RequirePermission("monitor:job:resume")]
    public async Task<R<object?>> Resume([FromBody] JobGroupRequest request, CancellationToken ct)
    {
        await jobScheduler.ResumeAsync(request.Group, ct);
        return R.Ok();
    }
}