import type { ID, PageQuery, PageResult } from '@/api/common';

import type { FlowDelegate, FlowDelegateForm } from './model';

import { alovaInstance } from '@/utils/http';

/** 委托代理分页（keyword 匹配备注） */
export function flowDelegateList(
  params?: PageQuery & {
    delegateId?: ID;
    delegatorId?: ID;
    enabled?: number;
    scopeType?: string;
  },
) {
  return alovaInstance.get<PageResult<FlowDelegate>>(
    '/workflow/delegate/list',
    {
      params,
    },
  );
}

/** 委托代理详情 */
export function flowDelegateInfo(id: ID) {
  return alovaInstance.get<FlowDelegate>(`/workflow/delegate/${id}`);
}

export function flowDelegateAdd(data: FlowDelegateForm) {
  return alovaInstance.postWithMsg<ID>('/workflow/delegate', data);
}

export function flowDelegateUpdate(data: FlowDelegateForm) {
  return alovaInstance.putWithMsg<FlowDelegate>('/workflow/delegate', data);
}

export function flowDelegateDelete(ids: ID[]) {
  return alovaInstance.deleteWithMsg<FlowDelegate>(`/workflow/delegate/${ids}`);
}
