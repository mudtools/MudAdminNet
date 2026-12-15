using MudAdmin.Api.Contracts.Dtos.Monitor;
using MudAdmin.Api.Contracts.Querying;

namespace MudAdmin.Application.Monitor;

// 读侧说明（方案 B）：Query 定义在应用层，实现位于 Infrastructure/ReadModels/Monitor/JobOverviewQueryHandler.cs。

/// <summary>
/// 调度概览（GET /monitor/job/overview?hours=1|24|168）：
/// 执行次数/成功率/平均耗时/失败次数 + 失败 Top5 + 即将触发 Top5 + 在线实例数。
/// </summary>
public sealed record GetJobOverviewQuery(int Hours) : IQuery<JobOverviewVo>;

/// <summary>调度实例列表（GET /monitor/job/instances）</summary>
public sealed record GetJobInstanceQuery : IQuery<IReadOnlyList<JobInstanceVo>>;

/// <summary>
/// 自定义定时任务定义列表（调度中心列表归并、导出与日志展示名关联共用；按创建时间倒序）。
/// </summary>
public sealed record GetCustomJobListQuery : IQuery<IReadOnlyList<CustomJobVo>>;

/// <summary>自定义定时任务详情（表单回显与详情展示）</summary>
public sealed record GetCustomJobDetailQuery(long JobId) : IQuery<CustomJobVo?>;
