import type { ID, PageQuery, PageResult } from '@/api/common';

import type { FlowTrigger, FlowTriggerRecord } from './model';

import { alovaInstance } from '@/utils/http';

/** 触发器分页（keyword 匹配编码/名称/事件名） */
export function flowTriggerList(params?: PageQuery) {
  return alovaInstance.get<PageResult<FlowTrigger>>('/workflow/triggers/list', {
    params,
  });
}

/** 触发器详情（密钥不回显） */
export function flowTriggerInfo(id: ID) {
  return alovaInstance.get<FlowTrigger>(`/workflow/triggers/${id}`);
}

export function flowTriggerAdd(data: Partial<FlowTrigger>) {
  return alovaInstance.postWithMsg<FlowTrigger>('/workflow/triggers', data);
}

export function flowTriggerUpdate(data: Partial<FlowTrigger>) {
  return alovaInstance.putWithMsg<FlowTrigger>('/workflow/triggers', data);
}

export function flowTriggerDelete(ids: ID[]) {
  return alovaInstance.deleteWithMsg<FlowTrigger>(`/workflow/triggers/${ids}`);
}

/** 触发记录分页（按触发器 id） */
export function flowTriggerRecords(id: ID, params?: PageQuery) {
  return alovaInstance.get<PageResult<FlowTriggerRecord>>(
    `/workflow/triggers/${id}/records`,
    { params },
  );
}
