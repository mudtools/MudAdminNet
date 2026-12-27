import type { IDS, PageResult } from '@/api/common';

import type { OperationLog, OperationLogQuery } from './model';

import { commonExport } from '@/api/helper';
import { runtime } from '@/runtime';

enum Api {
  operLogClean = '/monitor/operlog/clean',
  operLogExport = '/monitor/operlog/export',
  operLogList = '/monitor/operlog/list',
  root = '/monitor/operlog',
}

/**
 * 操作日志分页
 * @param params 查询参数
 * @returns 分页结果
 */
export function operLogList(params?: OperationLogQuery) {
  return runtime.http.get<PageResult<OperationLog>>(Api.operLogList, {
    params,
  });
}

/**
 * 删除操作日志
 * @param operIds id/ids
 */
export function operLogDelete(operIds: IDS) {
  return runtime.http.deleteWithMsg<void>(`${Api.root}/${operIds}`);
}

/**
 * 清空全部分页日志
 */
export function operLogClean() {
  return runtime.http.deleteWithMsg<void>(Api.operLogClean);
}

/**
 * 导出操作日志
 * @param data 查询参数
 */
export function operLogExport(data: OperationLogQuery) {
  return commonExport(Api.operLogExport, data);
}
