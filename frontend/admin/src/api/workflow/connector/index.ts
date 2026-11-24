import type { ID, PageQuery, PageResult } from '@/api/common';

import type {
  FlowConnector,
  FlowConnectorOption,
  FlowConnectorTestResult,
} from './model';

import { alovaInstance } from '@/utils/http';

/** 连接器分页（keyword 匹配编码/名称/基础地址） */
export function flowConnectorList(params?: PageQuery) {
  return alovaInstance.get<PageResult<FlowConnector>>(
    '/workflow/connectors/list',
    { params },
  );
}

/** 启用中的连接器选项（设计器引用） */
export function flowConnectorOptions() {
  return alovaInstance.get<FlowConnectorOption[]>(
    '/workflow/connectors/options',
  );
}

/** 连接器详情（密钥不回显） */
export function flowConnectorInfo(id: ID) {
  return alovaInstance.get<FlowConnector>(`/workflow/connectors/${id}`);
}

export function flowConnectorAdd(data: Partial<FlowConnector>) {
  return alovaInstance.postWithMsg<FlowConnector>('/workflow/connectors', data);
}

export function flowConnectorUpdate(data: Partial<FlowConnector>) {
  return alovaInstance.putWithMsg<FlowConnector>('/workflow/connectors', data);
}

export function flowConnectorDelete(ids: ID[]) {
  return alovaInstance.deleteWithMsg<FlowConnector>(
    `/workflow/connectors/${ids}`,
  );
}

/** 连通性测试（失败原因以结果返回，不抛错） */
export function flowConnectorTest(
  id: ID,
  data: { body?: string; path?: string },
) {
  return alovaInstance.post<FlowConnectorTestResult>(
    `/workflow/connectors/${id}/test`,
    data,
  );
}
