import type { IDS, PageQuery, PageResult } from '@/api/common';

import type { JobLog } from './model';

import { commonExport } from '@/api/helper';
import { alovaInstance } from '@/utils/http';

enum Api {
  jobLogClean = '/monitor/jobLog/clean',
  jobLogExport = '/monitor/jobLog/export',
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
 * 导出调度日志（筛选条件走 query，与列表同形状）
 * @param data 查询参数
 * @returns blob
 */
export function jobLogExport(data: Record<string, any>) {
  return commonExport(Api.jobLogExport, data);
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
