import type { IDS, PageQuery, PageResult } from '@/api/common';

import type { JobLog } from './model';

import { alovaInstance } from '@/utils/http';

enum Api {
  jobLogClean = '/monitor/jobLog/clean',
  jobLogList = '/monitor/jobLog/list',
  root = '/monitor/jobLog',
}

/**
 * 调度日志分页
 * @param params 查询参数
 * @returns 分页结果
 */
export function jobLogList(params?: PageQuery) {
  return alovaInstance.get<PageResult<JobLog>>(Api.jobLogList, {
    params,
  });
}

/**
 * 删除调度日志
 * @param jobLogIds id/ids
 */
export function jobLogDelete(jobLogIds: IDS) {
  return alovaInstance.deleteWithMsg<void>(`${Api.root}/${jobLogIds}`);
}

/**
 * 清空全部调度日志
 */
export function jobLogClean() {
  return alovaInstance.deleteWithMsg<void>(Api.jobLogClean);
}
