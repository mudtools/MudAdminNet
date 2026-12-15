/** 调度任务信息（GET /monitor/job/list） */
export interface JobInfo {
  /** 任务名（Quartz JobKey.Name，等于执行器名；单任务暂停/恢复使用） */
  name: string;
  /** 调度分组（Quartz JobKey.Group） */
  group: string;
  /** 执行器标识（与 name 一致） */
  executor: string;
  /** 执行器说明 */
  description?: null | string;
  /** 失败重试次数 */
  maxRetryTimes: number;
  /** 重试间隔（秒） */
  retryInterval: number;
  /** 是否已在调度器中登记触发器 */
  scheduled: boolean;
  /** 触发方式：cron / interval / manual */
  triggerType: 'cron' | 'interval' | 'manual';
  /** cron 表达式（triggerType=cron） */
  cron?: null | string;
  /** 固定间隔秒数（triggerType=interval） */
  intervalSeconds?: null | number;
  /** 下次触发时间（ISO 8601；无触发器为 null） */
  nextFireTime?: null | string;
  /** 是否已暂停 */
  paused: boolean;
  /** 管理面是否可写（AdoJobStore 共享才为 true；false 时写操作置灰） */
  manageable: boolean;
  /** 执行端注册的默认任务参数（JSON 字符串） */
  jobParams?: null | string;
  /** 执行端是否已注册该执行器（false 时触发/暂停不生效） */
  registered: boolean;
  /** 自定义任务定义 ID（字符串，超 JS 安全整数；系统任务为 null） */
  jobId?: null | string;
  /** 自定义任务 Quartz JobKey.Name（custom-{JobId}；系统任务同 name） */
  jobKey?: null | string;
  /** 自定义任务展示名（job_name；系统任务为 null） */
  displayName?: null | string;
  /** 来源：system / custom */
  source?: JobSource | null;
  /** 同步状态：synced / pending / executorMissing */
  syncState?: JobSyncState | null;
  /** 触发器状态（NORMAL/PAUSED/ERROR；无触发器为 null），用于区分人为暂停与触发器异常 */
  triggerState?: null | string;
}

/** 任务来源 */
export type JobSource = 'custom' | 'system';

/** 自定义任务同步状态 */
export type JobSyncState = 'executorMissing' | 'pending' | 'synced';

/** 触发任务请求（name=系统任务寻址；jobKey+group=自定义任务寻址；二选一） */
export interface TriggerJobRequest {
  /** 执行器名（系统任务） */
  name?: null | string;
  /** 自定义任务 Quartz JobKey.Name */
  jobKey?: null | string;
  /** 自定义任务分组（固定 custom） */
  group?: null | string;
  /** 任务参数（JSON 字符串，可选） */
  jobParams?: null | string;
  /** 流程上下文（可选） */
  wfContext?: null | string;
}

/** 可开放执行器目录项（GET /monitor/job/executors） */
export interface CustomJobExecutor {
  /** 执行器名（创建后不可修改） */
  name: string;
  /** 执行器说明 */
  description?: null | string;
  /** 执行参数说明（表单提示用） */
  paramsHint?: null | string;
  /** 执行参数是否必填 */
  paramsRequired: boolean;
  /** 执行器分组 */
  group?: null | string;
  /** 是否开放自定义调度 */
  customSchedulable?: boolean;
  /** 执行参数语义契约（JSON Schema 子集文本） */
  paramsSchema?: null | string;
  /** 默认最大重试次数 */
  maxRetryTimes?: number;
  /** 默认重试间隔（秒） */
  retryInterval?: number;
}

/** 自定义定时任务（列表行/详情/保存响应共用） */
export interface CustomJob {
  /** 任务 ID（字符串，超 JS 安全整数） */
  jobId: string;
  /** Quartz JobKey.Name（custom-{JobId}） */
  jobKey: string;
  /** 任务名称（展示名） */
  jobName: string;
  /** 执行器名 */
  executorName: string;
  /** 调度分组（固定 custom） */
  jobGroup: string;
  /** 任务描述 */
  description?: null | string;
  /** 触发方式：cron / interval / manual */
  triggerType: 'cron' | 'interval' | 'manual';
  /** cron 表达式（triggerType=cron） */
  cronExpression?: null | string;
  /** 固定间隔秒数（triggerType=interval） */
  intervalSeconds?: null | number;
  /** 任务参数（JSON 字符串） */
  jobParams?: null | string;
  /** 最大重试次数覆盖（null = 用执行器默认） */
  maxRetryTimes?: null | number;
  /** 重试间隔秒数覆盖（null = 用执行器默认） */
  retryInterval?: null | number;
  /** 是否暂停 */
  paused: boolean;
  /** 创建时间 */
  createTime?: null | string;
  /** 更新时间 */
  updateTime?: null | string;
}

/** 新增/修改自定义任务请求 */
export interface CustomJobRequest {
  /** 任务 ID（修改必填；新增留空） */
  jobId?: null | string;
  /** 任务名称 */
  jobName: string;
  /** 执行器名（修改时必须与原值一致） */
  executorName: string;
  /** 触发方式 */
  triggerType: 'cron' | 'interval' | 'manual';
  /** cron 表达式 */
  cronExpression?: null | string;
  /** 固定间隔秒数 */
  intervalSeconds?: null | number;
  /** 任务参数（JSON 字符串） */
  jobParams?: null | string;
  /** 最大重试次数覆盖 */
  maxRetryTimes?: null | number;
  /** 重试间隔秒数覆盖 */
  retryInterval?: null | number;
  /** 任务描述 */
  description?: null | string;
  /** 是否暂停 */
  paused: boolean;
}

/** 分组暂停/恢复请求 */
export interface JobGroupRequest {
  group: string;
}

/** 调度实例（GET /monitor/job/instances） */
export interface JobInstance {
  instanceId: string;
  /** 角色：api / worker / unknown */
  role: string;
  /** 最后心跳时间（已失联为 null） */
  lastHeartbeatAt?: null | string;
  /** 心跳是否有效 */
  online: boolean;
  /** 是否为当前宿主 */
  current: boolean;
}

/** 失败 Top N */
export interface JobFailureTop {
  jobName: string;
  jobGroup: string;
  failures: number;
  lastFailureAt?: null | string;
  /** 自定义任务展示名（回退 jobName） */
  jobDisplayName?: null | string;
}

/** 即将触发 Top N */
export interface JobUpcoming {
  jobName: string;
  jobGroup: string;
  nextFireTime: string;
  cron?: null | string;
  intervalSeconds?: null | number;
  /** 自定义任务展示名（回退 jobName） */
  jobDisplayName?: null | string;
}

/** 调度概览（GET /monitor/job/overview） */
export interface JobOverview {
  /** 统计窗口（小时） */
  hours: number;
  executions: number;
  success: number;
  failed: number;
  /** 成功率（百分比，保留一位小数） */
  successRate: number;
  /** 平均耗时（毫秒，成功任务） */
  averageCostMs: number;
  /** 全角色在线实例数（含管理端自身，保留历史口径） */
  onlineInstances: number;
  /**
   * 执行端运行态（docs/需求说明-06-AI知识库.md）：
   * online=有在线 Worker / offline=Worker 全部失联 / noRecord=无 Worker 注册记录 /
   * undetectable=单机注册表（InstanceRegistry=Single）无法跨进程检测，不误报
   */
  workerStatus: 'noRecord' | 'offline' | 'online' | 'undetectable';
  /** role=worker 且心跳有效的实例数 */
  workerOnlineCount: number;
  /** 当前实例注册表模式（Scheduling:InstanceRegistry 生效值） */
  instanceRegistry: string;
  /** AdoJobStore 是否生效（连接串解析回落后口径） */
  useAdoStore: boolean;
  failureTop: JobFailureTop[];
  upcoming: JobUpcoming[];
}
