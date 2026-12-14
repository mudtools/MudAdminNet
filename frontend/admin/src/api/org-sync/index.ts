import type { ID, IDS, PageQuery, PageResult } from '@/api/common';

import type {
  OrgSyncItemLogVo,
  OrgSyncRunResult,
  OrgSyncRunVo,
  OrgSyncSourceForm,
  OrgSyncSourceVo,
} from './model';

import { runtime } from '@/runtime';

enum Api {
  root = '/system/org-sync',
  runs = '/system/org-sync/runs',
  sources = '/system/org-sync/sources',
}

/**
 * 同步源列表（不含凭据）
 * @param enabledOnly 仅启用；不传返回全部
 */
export function orgSyncSourceList(enabledOnly?: boolean) {
  return runtime.http.get<OrgSyncSourceVo[]>(Api.sources, {
    params: enabledOnly === undefined ? undefined : { enabledOnly },
  });
}

/**
 * 同步源详情
 * @param id id
 */
export function orgSyncSourceInfo(id: ID) {
  return runtime.http.get<OrgSyncSourceVo>(`${Api.sources}/${id}`);
}

/**
 * 新增同步源
 * @param data 表单数据（含凭据）
 * @returns 新主键
 */
export function orgSyncSourceAdd(data: OrgSyncSourceForm) {
  return runtime.http.postWithMsg<ID>(Api.sources, data);
}

/**
 * 修改同步源（含启用状态与范围开关）
 * @param data 表单数据（主键取 id）
 */
export function orgSyncSourceUpdate(data: OrgSyncSourceForm) {
  return runtime.http.putWithMsg<void>(`${Api.sources}/${data.id}`, data);
}

/**
 * 删除同步源
 * @param ids 逗号分隔主键
 */
export function orgSyncSourceRemove(ids: IDS) {
  return runtime.http.deleteWithMsg<void>(`${Api.sources}/${ids}`);
}

/**
 * 连通性探针（只验凭据，不拉数据、不写库）
 * @param id 同步源主键
 */
export function orgSyncSourceProbe(id: ID) {
  return runtime.http.postWithMsg<unknown>(`${Api.sources}/${id}/probe`, {});
}

/**
 * 试运行（只出计划摘要，不写任何表）
 * @param id 同步源主键
 */
export function orgSyncDryRun(id: ID) {
  return runtime.http.postWithMsg<OrgSyncRunResult>(
    `${Api.sources}/${id}/dry-run`,
    {},
  );
}

/**
 * 立即执行（真实写入，按块事务）
 * @param id 同步源主键
 */
export function orgSyncRun(id: ID) {
  return runtime.http.postWithMsg<OrgSyncRunResult>(
    `${Api.sources}/${id}/run`,
    {},
  );
}

/**
 * 运行记录分页
 * @param params 分页与筛选（sourceId 可空）
 */
export function orgSyncRunList(params: PageQuery & { sourceId?: ID }) {
  return runtime.http.get<PageResult<OrgSyncRunVo>>(Api.runs, { params });
}

/**
 * 运行详情
 * @param id 运行主键
 */
export function orgSyncRunInfo(id: ID) {
  return runtime.http.get<OrgSyncRunVo>(`${Api.runs}/${id}`);
}

/**
 * 运行明细（异常排查入口）
 * @param id 运行主键
 */
export function orgSyncRunItems(id: ID) {
  return runtime.http.get<OrgSyncItemLogVo[]>(`${Api.runs}/${id}/items`);
}
