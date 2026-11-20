/** 调度执行器信息（GET /monitor/job/list） */
export interface JobInfo {
  /** 执行器名（触发时使用） */
  name: string;
  /** 调度分组 */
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
