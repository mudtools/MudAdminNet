import type { ID, PageQuery, PageResult } from '@/api/common';

import type { FlowDelegate, FlowDelegateForm } from './model';

import { runtime } from '@/runtime';

/** 委托代理分页（keyword 匹配备注） */
export function flowDelegateList(
  params?: PageQuery & {
    delegateId?: ID;
    delegatorId?: ID;
    enabled?: number;
    scopeType?: string;
  },
) {
  return runtime.http.get<PageResult<FlowDelegate>>('/workflow/delegate/list', {
    params,
  });
}

/** 委托代理详情 */
export function flowDelegateInfo(id: ID) {
  return runtime.http.get<FlowDelegate>(`/workflow/delegate/${id}`);
}

export function flowDelegateAdd(data: FlowDelegateForm) {
  return runtime.http.postWithMsg<ID>('/workflow/delegate', data);
}

export function flowDelegateUpdate(data: FlowDelegateForm) {
  return runtime.http.putWithMsg<FlowDelegate>('/workflow/delegate', data);
}

export function flowDelegateDelete(ids: ID[]) {
  return runtime.http.deleteWithMsg<FlowDelegate>(`/workflow/delegate/${ids}`);
}
