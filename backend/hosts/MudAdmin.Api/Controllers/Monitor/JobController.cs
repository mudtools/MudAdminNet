using Mediator;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using MudAdmin.Api.Contracts.Dtos.Monitor;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Documents.Excel;
using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Api.Filters;
using MudAdmin.Application.Monitor;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Log;
using MudAdmin.SharedKernel.Web;

namespace MudAdmin.Api.Controllers.Monitor;

/// <summary>
/// 调度中心控制器（docs/需求说明-01-系统基础设施.md）：
/// 提供执行器运行态枚举 / 手动触发 / 分组与单任务暂停恢复 / 概览 / 实例。
/// 管理端宿主（Scheduling:ManageOnly）只操作共享 JobStore（生产 AdoJobStore 集群）中的任务，
/// 不创建触发器；实际调度执行由 JobWorker 承担。
/// 内存 JobStore 下（Manageable=false）写操作一律拒绝并返回明确原因，避免"暂停成功但任务照跑"。
/// 权限点：monitor:job:list / trigger / pause / resume / add / edit / remove（后三者仅作用于自定义任务）。
/// </summary>
[ApiController]
[OperLog("调度任务")]
[Route("monitor/job")]
[Authorize]
public sealed class JobController(
    IJobScheduler jobScheduler,
    IJobExecutorRegistry registry,
    IMediator mediator,
    IExcelExporter excelExporter,
    IExportNaming exportNaming) : ControllerBase
{
    /// <summary>调度任务列表（GET /monitor/job/list）：执行器元数据 + 触发器运行态</summary>
    [OperLog("调度任务", BusinessType.Query, Action = "查询任务列表", Target = "调度任务")]
    [HttpGet("list")]
    [RequirePermission("monitor:job:list")]
    public async Task<R<List<JobInfoVo>>> List(CancellationToken ct)
        => R.Ok(await BuildJobInfosAsync(ct));

    /// <summary>导出调度任务（POST /monitor/job/export；只读，复用 list 权限）</summary>
    [HttpPost("export")]
    [OperLog("调度任务", BusinessType.Export, Action = "导出调度任务", Target = "调度任务", IsSaveResponseData = false)]
    [RequirePermission("monitor:job:list")]
    public async Task<FileContentResult> Export(CancellationToken ct)
    {
        var jobs = await BuildJobInfosAsync(ct);
        var rows = jobs.Select(JobInfoExportVo.From).ToList();

        var content = await excelExporter.ExportAsync(rows, "调度任务", ct);
        var file = new ExcelFile(content, exportNaming.Timestamped("调度任务"));
        return File(file.Content, ExcelFile.ContentType, file.FileName);
    }

    /// <summary>调度概览（GET /monitor/job/overview?hours=1|24|168）</summary>
    [OperLog("调度任务", BusinessType.Query, Action = "查询调度概览", Target = "调度任务")]
    [HttpGet("overview")]
    [RequirePermission("monitor:job:list")]
    public async Task<R<JobOverviewVo>> Overview([FromQuery] int hours = 24, CancellationToken ct = default)
        => R.Ok(await mediator.Send(new GetJobOverviewQuery(hours), ct));

    /// <summary>在线实例列表（GET /monitor/job/instances）</summary>
    [OperLog("调度任务", BusinessType.Query, Action = "查询在线实例", Target = "调度任务")]
    [HttpGet("instances")]
    [RequirePermission("monitor:job:list")]
    public async Task<R<IReadOnlyList<JobInstanceVo>>> Instances(CancellationToken ct)
        => R.Ok(await mediator.Send(new GetJobInstanceQuery(), ct));

/// <summary>可开放执行器目录（GET /monitor/job/executors）：仅返回显式开放的执行器</summary>
[OperLog("调度任务", BusinessType.Query, Action = "查询可调度执行器", Target = "调度任务")]
[HttpGet("executors")]
[RequirePermission("monitor:job:list")]
public R<List<CustomJobExecutorVo>> Executors()
    => R.Ok(registry.All.Values
        .Where(static descriptor => descriptor.CustomSchedulable
            && !string.Equals(descriptor.Group, SchedulingConstants.DemoGroup, StringComparison.OrdinalIgnoreCase))
        .Select(static descriptor => new CustomJobExecutorVo(
            descriptor.Name, descriptor.Description, descriptor.ParamsHint, descriptor.ParamsRequired)
        {
            Group = descriptor.Group,
            CustomSchedulable = true,
            ParamsSchema = descriptor.ParamsSchema,
            MaxRetryTimes = descriptor.MaxRetryTimes,
            RetryInterval = descriptor.RetryInterval
        })
        .OrderBy(static item => item.Name, StringComparer.OrdinalIgnoreCase)
        .ToList());

/// <summary>新建自定义定时任务（POST /monitor/job/custom）</summary>
[HttpPost("custom")]
[OperLog("调度任务", BusinessType.Insert, Action = "新增自定义任务", Target = "调度任务")]
[RequirePermission("monitor:job:add")]
public async Task<R<CustomJobVo>> AddCustom([FromBody] CustomJobBo body, CancellationToken ct)
    => R.Ok(await mediator.Send(new AddSysJobCommand(body), ct));

/// <summary>修改自定义定时任务（PUT /monitor/job/custom/{jobId}；执行器不可变）</summary>
[HttpPut("custom/{jobId}")]
[OperLog("调度任务", BusinessType.Update, Action = "修改自定义任务", Target = "调度任务", TargetRouteKey = "jobId")]
[RequirePermission("monitor:job:edit")]
public async Task<R<CustomJobVo>> UpdateCustom([FromRoute] string jobId, [FromBody] CustomJobBo body,
    CancellationToken ct)
{
    if (!long.TryParse(jobId, out var id))
    {
        return R.Fail<CustomJobVo>("任务 ID 非法");
    }

    body = body with { JobId = id };
    return R.Ok(await mediator.Send(new UpdateSysJobCommand(body), ct));
}

/// <summary>删除自定义定时任务（DELETE /monitor/job/custom/{jobId}；历史日志保留）</summary>
[HttpDelete("custom/{jobId}")]
[OperLog("调度任务", BusinessType.Delete, Action = "删除自定义任务", Target = "调度任务", TargetRouteKey = "jobId")]
[RequirePermission("monitor:job:remove")]
public async Task<R<bool>> DeleteCustom([FromRoute] string jobId, CancellationToken ct)
{
    if (!long.TryParse(jobId, out var id))
    {
        return R.Fail<bool>("任务 ID 非法");
    }

    try
    {
        return R.Ok(await mediator.Send(new DeleteSysJobCommand(id), ct));
    }
    catch (DomainException ex)
    {
        return R.Fail<bool>(ex.Message);
    }
}

/// <summary>暂停自定义定时任务（POST /monitor/job/custom/{jobId}/pause；只改定义，不受 Manageable 限制）</summary>
[HttpPost("custom/{jobId}/pause")]
[OperLog("调度任务", BusinessType.Update, Action = "暂停自定义任务", Target = "调度任务", TargetRouteKey = "jobId")]
[RequirePermission("monitor:job:pause")]
public async Task<R<bool>> PauseCustom([FromRoute] string jobId, CancellationToken ct)
{
    if (!long.TryParse(jobId, out var id))
    {
        return R.Fail<bool>("任务 ID 非法");
    }

    try
    {
        return R.Ok(await mediator.Send(new PauseSysJobCommand(id), ct));
    }
    catch (DomainException ex)
    {
        return R.Fail<bool>(ex.Message);
    }
}

/// <summary>恢复自定义定时任务（POST /monitor/job/custom/{jobId}/resume；只改定义，不受 Manageable 限制）</summary>
[HttpPost("custom/{jobId}/resume")]
[OperLog("调度任务", BusinessType.Update, Action = "恢复自定义任务", Target = "调度任务", TargetRouteKey = "jobId")]
[RequirePermission("monitor:job:resume")]
public async Task<R<bool>> ResumeCustom([FromRoute] string jobId, CancellationToken ct)
{
    if (!long.TryParse(jobId, out var id))
    {
        return R.Fail<bool>("任务 ID 非法");
    }

    try
    {
        return R.Ok(await mediator.Send(new ResumeSysJobCommand(id), ct));
    }
    catch (DomainException ex)
    {
        return R.Fail<bool>(ex.Message);
    }
}

/// <summary>触发某个执行器（POST /monitor/job/trigger，body: { name | jobKey + group, jobParams }）</summary>
[HttpPost("trigger")]
[OperLog("调度任务", BusinessType.Other, Action = "手动触发任务", Target = "执行器")]
[RequirePermission("monitor:job:trigger")]
public async Task<R<object?>> Trigger([FromBody] TriggerJobRequest request, CancellationToken ct)
{
    var hasName = !string.IsNullOrWhiteSpace(request.Name);
    var hasKey = !string.IsNullOrWhiteSpace(request.JobKey);
    if (!hasName && !hasKey)
    {
        return R.Fail("执行器名（name）或任务标识（jobKey）不能同时为空");
    }

    if (hasKey && string.IsNullOrWhiteSpace(request.Group))
    {
        return R.Fail("按任务标识触发时必须提供分组（group）");
    }

    if (!jobScheduler.Manageable)
    {
        return R.Fail(NotManageableMessage);
    }

    try
    {
        if (hasKey)
        {
            await jobScheduler.TriggerByKeyAsync(request.JobKey!, request.Group!, request.JobParams, request.WfContext, ct);
        }
        else
        {
            await jobScheduler.TriggerAsync(request.Name!, request.JobParams, request.WfContext, ct);
        }

        return R.Ok();
    }
    catch (KeyNotFoundException ex)
    {
        return R.Fail(ex.Message);
    }
}

    /// <summary>暂停指定分组任务（POST /monitor/job/pause，body: { group }）</summary>
    [HttpPost("pause")]
    [OperLog("调度任务", BusinessType.Update, Action = "暂停任务分组", Target = "任务分组")]
    [RequirePermission("monitor:job:pause")]
    public async Task<R<object?>> Pause([FromBody] JobGroupRequest request, CancellationToken ct)
    {
        if (!jobScheduler.Manageable)
        {
            return R.Fail(NotManageableMessage);
        }

        await jobScheduler.PauseAsync(request.Group, ct);
        return R.Ok();
    }

    /// <summary>恢复指定分组任务（POST /monitor/job/resume，body: { group }）</summary>
    [HttpPost("resume")]
    [OperLog("调度任务", BusinessType.Update, Action = "恢复任务分组", Target = "任务分组")]
    [RequirePermission("monitor:job:resume")]
    public async Task<R<object?>> Resume([FromBody] JobGroupRequest request, CancellationToken ct)
    {
        if (!jobScheduler.Manageable)
        {
            return R.Fail(NotManageableMessage);
        }

        await jobScheduler.ResumeAsync(request.Group, ct);
        return R.Ok();
    }

    /// <summary>暂停单个任务（POST /monitor/job/{name}/pause?group=mudadmin）</summary>
    [HttpPost("{name}/pause")]
    [OperLog("调度任务", BusinessType.Update, Action = "暂停任务", Target = "任务", TargetRouteKey = "name")]
    [RequirePermission("monitor:job:pause")]
    public async Task<R<object?>> PauseJob([FromRoute] string name, [FromQuery] string group = "mudadmin",
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return R.Fail("任务名（name）不能为空");
        }

        if (!jobScheduler.Manageable)
        {
            return R.Fail(NotManageableMessage);
        }

        try
        {
            await jobScheduler.PauseJobAsync(name, group, ct);
            return R.Ok();
        }
        catch (KeyNotFoundException ex)
        {
            return R.Fail(ex.Message);
        }
    }

    /// <summary>恢复单个任务（POST /monitor/job/{name}/resume?group=mudadmin）</summary>
    [HttpPost("{name}/resume")]
    [OperLog("调度任务", BusinessType.Update, Action = "恢复任务", Target = "任务", TargetRouteKey = "name")]
    [RequirePermission("monitor:job:resume")]
    public async Task<R<object?>> ResumeJob([FromRoute] string name, [FromQuery] string group = "mudadmin",
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return R.Fail("任务名（name）不能为空");
        }

        if (!jobScheduler.Manageable)
        {
            return R.Fail(NotManageableMessage);
        }

        try
        {
            await jobScheduler.ResumeJobAsync(name, group, ct);
            return R.Ok();
        }
        catch (KeyNotFoundException ex)
        {
            return R.Fail(ex.Message);
        }
    }

    /// <summary>
    /// 列表快照：定义 + 运行态的合并口径统一收敛在 <see cref="JobListSnapshotBuilder"/>（GAP-9），AI 工具同口径复用。
    /// </summary>
    private async Task<List<JobInfoVo>> BuildJobInfosAsync(CancellationToken ct)
        => JobListSnapshotBuilder.Build(
            jobScheduler.Manageable,
            await jobScheduler.GetJobsAsync(ct),
            registry.All,
            await mediator.Send(new GetCustomJobListQuery(), ct));

    /// <summary>内存 JobStore 下的统一拒绝文案（前端据此提示"仅观察"）</summary>
    private const string NotManageableMessage =
        "当前为内存调度模式（Scheduling:UseAdoStore=false）：管理端与执行端不是同一个 JobStore，写操作不会生效";
}
