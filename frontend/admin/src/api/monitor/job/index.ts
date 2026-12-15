import type {
  CustomJob,
  CustomJobExecutor,
  CustomJobRequest,
  JobInfo,
  JobInstance,
  JobOverview,
  TriggerJobRequest,
} from './model';

import { commonExport } from '@/api/helper';
import { runtime } from '@/runtime';

enum Api {
  executors = '/monitor/job/executors',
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
  return runtime.http.get<JobInfo[]>(Api.list);
}

/**
 * 调度概览（指标卡 + 失败/即将触发 Top5）
 * @param hours 统计窗口：1 / 24 / 168
 */
export function jobOverview(hours = 24) {
  return runtime.http.get<JobOverview>(Api.overview, { params: { hours } });
}

/**
 * 在线/失联实例列表
 */
export function jobInstances() {
  return runtime.http.get<JobInstance[]>(Api.instances);
}

/**
 * 可开放执行器目录（仅显式开放的执行器可被选用）
 */
export function jobExecutors() {
  return runtime.http.get<CustomJobExecutor[]>(Api.executors);
}

/**
 * 新增自定义定时任务
 */
export function addCustomJob(data: CustomJobRequest) {
  return runtime.http.postWithMsg<CustomJob>(`${Api.root}/custom`, data);
}

/**
 * 修改自定义定时任务（jobId 必须与原执行器一致）
 */
export function updateCustomJob(jobId: string, data: CustomJobRequest) {
  return runtime.http.putWithMsg<CustomJob>(
    `${Api.root}/custom/${jobId}`,
    data,
  );
}

/**
 * 删除自定义定时任务（执行历史保留）
 */
export function deleteCustomJob(jobId: string) {
  return runtime.http.deleteWithMsg<boolean>(`${Api.root}/custom/${jobId}`);
}

/**
 * 暂停自定义定时任务（定义级，由执行端收敛到触发器）
 */
export function pauseCustomJob(jobId: string) {
  return runtime.http.postWithMsg<boolean>(`${Api.root}/custom/${jobId}/pause`);
}

/**
 * 恢复自定义定时任务
 */
export function resumeCustomJob(jobId: string) {
  return runtime.http.postWithMsg<boolean>(
    `${Api.root}/custom/${jobId}/resume`,
  );
}

/**
 * 手动触发指定执行器（一次性执行，不影响既有触发器）
 */
export function triggerJob(data: TriggerJobRequest) {
  return runtime.http.postWithMsg<null>(`${Api.root}/trigger`, data);
}

/**
 * 暂停指定分组的全部触发器
 */
export function pauseJobs(group: string) {
  return runtime.http.postWithMsg<null>(`${Api.root}/pause`, { group });
}

/**
 * 恢复指定分组的全部触发器
 */
export function resumeJobs(group: string) {
  return runtime.http.postWithMsg<null>(`${Api.root}/resume`, { group });
}

/**
 * 暂停单个任务（name = Quartz JobKey.Name）
 */
export function pauseJob(name: string, group: string) {
  return runtime.http.postWithMsg<null>(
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
  return runtime.http.postWithMsg<null>(
    `${Api.root}/${name}/resume`,
    undefined,
    {
      params: { group },
    },
  );
}
