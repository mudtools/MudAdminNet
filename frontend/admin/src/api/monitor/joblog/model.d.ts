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
}
