import type { ID, PageQuery, PageResult } from '@/api/common';

import type { FlowTrigger, FlowTriggerRecord } from './model';

import { runtime } from '@/runtime';

/** 触发器分页（keyword 匹配编码/名称/事件名） */
export function flowTriggerList(params?: PageQuery) {
  return runtime.http.get<PageResult<FlowTrigger>>('/workflow/triggers/list', {
    params,
  });
}

/** 触发器详情（密钥不回显） */
export function flowTriggerInfo(id: ID) {
  return runtime.http.get<FlowTrigger>(`/workflow/triggers/${id}`);
}

export function flowTriggerAdd(data: Partial<FlowTrigger>) {
  return runtime.http.postWithMsg<FlowTrigger>('/workflow/triggers', data);
}

export function flowTriggerUpdate(data: Partial<FlowTrigger>) {
  return runtime.http.putWithMsg<FlowTrigger>('/workflow/triggers', data);
}

export function flowTriggerDelete(ids: ID[]) {
  return runtime.http.deleteWithMsg<FlowTrigger>(`/workflow/triggers/${ids}`);
}

/** 触发记录分页（按触发器 id） */
export function flowTriggerRecords(id: ID, params?: PageQuery) {
  return runtime.http.get<PageResult<FlowTriggerRecord>>(
    `/workflow/triggers/${id}/records`,
    { params },
  );
}
