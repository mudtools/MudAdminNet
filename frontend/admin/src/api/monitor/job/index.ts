import type {
  JobInfo,
  JobInstance,
  JobOverview,
  TriggerJobRequest,
} from './model';

import { commonExport } from '@/api/helper';
import { alovaInstance } from '@/utils/http';

enum Api {
  export = '/monitor/job/export',
  instances = '/monitor/job/instances',
  list = '/monitor/job/list',
  overview = '/monitor/job/overview',
  root = '/monitor/job',
}

/**
 * 导出调度任务清单（xlsx）
 */
export function jobExport() {
  return commonExport(Api.export, {});
}

/**
 * 调度任务列表（执行器元数据 + 触发器运行态）
 */
export function jobList() {
  return alovaInstance.get<JobInfo[]>(Api.list);
}

/**
 * 调度概览（指标卡 + 失败/即将触发 Top5）
 * @param hours 统计窗口：1 / 24 / 168
 */
export function jobOverview(hours = 24) {
  return alovaInstance.get<JobOverview>(Api.overview, { params: { hours } });
}

/**
 * 在线/失联实例列表
 */
export function jobInstances() {
  return alovaInstance.get<JobInstance[]>(Api.instances);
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

/**
 * 暂停单个任务（name = Quartz JobKey.Name）
 */
export function pauseJob(name: string, group: string) {
  return alovaInstance.postWithMsg<null>(
    `${Api.root}/${name}/pause`,
    undefined,
    {
      params: { group },
    },
  );
}

/**
 * 恢复单个任务
 */
export function resumeJob(name: string, group: string) {
  return alovaInstance.postWithMsg<null>(
    `${Api.root}/${name}/resume`,
    undefined,
    {
      params: { group },
    },
  );
}
