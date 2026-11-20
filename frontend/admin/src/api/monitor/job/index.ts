import type { JobInfo, TriggerJobRequest } from './model';

import { alovaInstance } from '@/utils/http';

enum Api {
  list = '/monitor/job/list',
  root = '/monitor/job',
}

/**
 * 已注册调度执行器列表（含是否已在调度器登记触发器）
 */
export function jobList() {
  return alovaInstance.get<JobInfo[]>(Api.list);
}

/**
 * 手动触发指定执行器（一次性执行，不影响既有触发器）
 */
export function triggerJob(data: TriggerJobRequest) {
  return alovaInstance.postWithMsg<null>(`${Api.root}/trigger`, data);
}

/**
 * 暂停指定分组的全部触发器
 */
export function pauseJobs(group: string) {
  return alovaInstance.postWithMsg<null>(`${Api.root}/pause`, { group });
}

/**
 * 恢复指定分组的全部触发器
 */
export function resumeJobs(group: string) {
  return alovaInstance.postWithMsg<null>(`${Api.root}/resume`, { group });
}
