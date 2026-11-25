export interface JobLog {
  jobLogId: string;
  jobName: string;
  jobGroup: string;
  executorName: string;
  jobParams: string;
  status: string;
  jobMessage: string;
  exceptionInfo: string;
  startTime: string;
  stopTime: string;
  costTime: number;
  /** 日志类型：execution 执行终态 / misfire 错过触发补偿 */
  logType?: null | string;
}
