namespace MudAdmin.SharedKernel.Options;

/// <summary>
/// 调度配置（对应源端 snail-job 服务端配置；docs/需求说明-01-系统基础设施.md）。
/// 默认 RAMJobStore（开发/演示），生产通过 UseAdoStore 切 AdoJobStore 持久化集群。
/// 时区不在本节配置：系统时区唯一来源是 <see cref="DisplayOptions.TimeZone"/>（Cron 解释与 Excel 导出共用）。
/// </summary>
public sealed class SchedulingOptions
{
    /// <summary>Quartz 调度器实例名（集群内唯一；生产建议容器名/IP）</summary>
    public string InstanceId { get; set; } = "job-worker-1";

    /// <summary>
    /// Quartz 调度器名（多执行端并存时必须显式声明且互不相同：JobWorker=mudadmin / AiWorker=mudadmin-ai）。
    /// 未配置时回落 "mudadmin"，保持单执行端部署兼容。
    /// </summary>
    public string SchedulerName { get; set; } = "mudadmin";

    /// <summary>
    /// 实例心跳角色：管理端固定 api；执行端默认 worker，可用本键区分同类执行端（如 AiWorker=ai-worker）。
    /// 只影响运维页实例列表的角色展示与执行端在线判定，不参与调度寻址。
    /// </summary>
    public string InstanceRole { get; set; } = "worker";

    /// <summary>默认线程池并发 Job 数（对齐 SnailJob 线程池）</summary>
    public int ThreadCount { get; set; } = 10;

    /// <summary>
    /// 管理端模式（Api 宿主使用）：只注册执行器 JobDetail（可持久化到共享 AdoJobStore），
    /// 不创建触发器、不参与广播投递；调度执行由 JobWorker 承担，避免双宿主重复触发。
    /// </summary>
    public bool ManageOnly { get; set; }

    /// <summary>是否启用 AdoJobStore 持久化（false = RAMJobStore；未完成安装或无可解析连接串时自动回退 RAM）</summary>
    public bool UseAdoStore { get; set; }

    /// <summary>AdoJobStore 数据源提供者（mysql/sqlserver/postgres/oracle/sqlite；sqlite 仅本地开发/测试）</summary>
    public string AdoProvider { get; set; } = "mysql";

    /// <summary>AdoJobStore 连接串</summary>
    public string ConnectionString { get; set; } = "";

    /// <summary>QRTZ_* 表前缀（与部署脚本一致）</summary>
    public string TablePrefix { get; set; } = "QRTZ_";

    /// <summary>是否启用集群（多实例共享 AdoJobStore，misfire 恢复）</summary>
    public bool EnableClustering { get; set; } = true;

    /// <summary>
    /// 实例注册表实现（StaticSharding 的实例全集来源）：
    /// Single（默认，单机固定返回自身）/ Redis（多实例心跳，见 docs/需求说明-01-系统基础设施.md）。
    /// </summary>
    public string InstanceRegistry { get; set; } = "Single";

    /// <summary>
    /// Redis 注册表租约（秒）：心跳时刻距今超过该值的实例不再参与分片，并在运维页标记为"已失联"。
    /// 心跳键本身保留更久（见 RedisInstanceRegistry.PresenceTtl），保证失联记录仍可展示。
    /// </summary>
    public int InstanceLeaseSeconds { get; set; } = 90;

    /// <summary>Redis 注册表心跳间隔（秒）</summary>
    public int InstanceHeartbeatSeconds { get; set; } = 30;

    /// <summary>调度执行日志（sys_job_log）保留天数，超期由 jobLogClean 任务清理；≤0 表示不清理</summary>
    public int JobLogRetentionDays { get; set; } = 30;

    /// <summary>
    /// 操作日志（sys_oper_log）保留天数，超期由 operLogClean 任务分批清理；≤0 表示不清理。
    /// 默认 180 天（等保留存 ≥6 个月），与调度日志的 30 天分开，避免审计证据被过早删除。
    /// </summary>
    public int OperLogRetentionDays { get; set; } = 180;

    /// <summary>
    /// AI 会话（sys_ai_chat_session / sys_ai_chat_turn）保留天数，超期由 aiChatSessionClean 任务分批清理；≤0 表示不清理。
    /// 默认 90 天：既满足"历史会话可回溯"，又避免对话正文无限增长。
    /// </summary>
    public int AiChatSessionRetentionDays { get; set; } = 90;

    /// <summary>
    /// 登录日志（sys_login_info）保留天数，超期由 loginInfoClean 任务分批清理；≤0 表示不清理。
    /// 默认 90 天：登录成功/失败记录是安全审计证据，保留期独立于操作日志，便于按需调大。
    /// </summary>
    public int LoginLogRetentionDays { get; set; } = 90;

    /// <summary>广播传输配置（嵌套节 Scheduling:Broadcast，与配置文件同构）</summary>
    public BroadcastRabbitMqOptions Broadcast { get; set; } = new();

    /// <summary>任务注册（对应源端 sj_job 种子；启动时由 JobSchedulerBootstrap 落调度器）</summary>
    public List<JobScheduleOptions> Jobs { get; set; } = [];
}

/// <summary>单个任务的调度注册描述（对应源端 sj_job 一条记录）</summary>
public sealed class JobScheduleOptions
{
    /// <summary>显示别名（写入 JobDataMap.displayName，不参与 JobKey/管理 API 寻址）</summary>
    public string Name { get; set; } = "";

    /// <summary>执行器名（对应源端 @JobExecutor(name)）：同时作为 Quartz JobKey.Name，管理 API 按它触发/暂停</summary>
    public string Type { get; set; } = "";

    /// <summary>Cron 表达式（trigger_type=1；与 IntervalSeconds 二选一，优先 Cron）</summary>
    public string? Cron { get; set; }

    /// <summary>固定间隔秒数（trigger_type=2，RepeatForever）</summary>
    public int? IntervalSeconds { get; set; }

    /// <summary>任务参数（对齐源 jobArgs.jobParams；静态分片任务用"from,to"）</summary>
    public string? Params { get; set; }

    /// <summary>分组（默认 mudadmin）</summary>
    public string Group { get; set; } = "mudadmin";

    /// <summary>最大重试次数覆盖（null = 用执行器特性/默认值；0 表示不重试）</summary>
    public int? MaxRetryTimes { get; set; }

    /// <summary>重试间隔秒数覆盖（null = 用执行器特性/默认值）</summary>
    public int? RetryInterval { get; set; }
}
