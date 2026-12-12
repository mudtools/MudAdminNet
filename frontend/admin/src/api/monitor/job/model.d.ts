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
}

/** 触发任务请求 */
export interface TriggerJobRequest {
  /** 执行器名 */
  name: string;
  /** 任务参数（JSON 字符串，可选） */
  jobParams?: null | string;
  /** 流程上下文（可选） */
  wfContext?: null | string;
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
}

/** 即将触发 Top N */
export interface JobUpcoming {
  jobName: string;
  jobGroup: string;
  nextFireTime: string;
  cron?: null | string;
  intervalSeconds?: null | number;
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
