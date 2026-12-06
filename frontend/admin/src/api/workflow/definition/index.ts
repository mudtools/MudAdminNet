import type { ID, IDS, PageQuery, PageResult } from '@/api/common';
import type { PublishFlowDefinitionBo } from '@mud/contracts/workflow';

import type {
  FlowDefinitionSaveBo,
  FlowDefinitionUpdateBo,
  ProcessDefinition,
} from './model';

import { runtime } from '@/runtime';

/**
 * 全部的流程定义
 * @param params 查询参数
 * @returns 分页
 */
export function workflowDefinitionList(params?: PageQuery) {
  return runtime.http.get<PageResult<ProcessDefinition>>(
    '/workflow/definition/list',
    { params },
  );
}

/**
 * 未发布的流程定义
 * @param params 查询参数
 * @returns 分页
 */
export function unPublishList(params?: PageQuery) {
  return runtime.http.get<PageResult<ProcessDefinition>>(
    '/workflow/definition/unPublishList',
    { params },
  );
}

/**
 * 获取历史流程定义列表
 * @param flowCode
 * @returns ProcessDefinition[]
 */
export function getHisListByKey(flowCode: string) {
  return runtime.http.get<ProcessDefinition[]>(
    `/workflow/definition/getHisListByKey/${flowCode}`,
  );
}

/**
 * 获取流程定义详细信息
 * @param id id
 * @returns ProcessDefinition
 */
export function workflowDefinitionInfo(id: ID) {
  return runtime.http.get<ProcessDefinition>(`/workflow/definition/${id}`);
}

/**
 * 新增流程定义
 * @param data 可写字段白名单
 */
export function workflowDefinitionAdd(data: FlowDefinitionSaveBo) {
  return runtime.http.postWithMsg<string>('/workflow/definition', data);
}

/**
 * 更新流程定义
 * @param data 可写字段白名单 + 并发修订号
 */
export function workflowDefinitionUpdate(data: FlowDefinitionUpdateBo) {
  return runtime.http.putWithMsg<void>('/workflow/definition', data);
}

/**
 * 发布流程定义
 * @param id id
 * @param body 定义修订号与在线表单草稿哈希
 */
export function workflowDefinitionPublish(
  id: ID,
  body: PublishFlowDefinitionBo,
) {
  return runtime.http.putWithMsg<boolean>(
    `/workflow/definition/publish/${id}`,
    body,
  );
}

/**
 * 取消发布流程定义
 * @param id id
 * @param expectedRevision 当前设计修订号
 */
export function workflowDefinitionUnPublish(id: ID, expectedRevision: string) {
  return runtime.http.putWithMsg<boolean>(
    `/workflow/definition/unPublish/${id}`,
    { expectedRevision },
  );
}

/**
 * 删除流程定义
 * @param ids idList
 */
export function workflowDefinitionDelete(ids: IDS) {
  return runtime.http.deleteWithMsg<void>(`/workflow/definition/${ids}`);
}

/**
 * 复制流程定义
 * @param id id
 */
export function workflowDefinitionCopy(id: ID) {
  return runtime.http.postWithMsg<void>(`/workflow/definition/copy/${id}`);
}

/**
 * 导入流程定义
 * @returns boolean
 */
export function workflowDefinitionImport(data: {
  category: ID;
  file: Blob | File;
}) {
  return runtime.http.postWithMsg<boolean>(
    '/workflow/definition/importDef',
    data,
    { headers: { 'Content-Type': 'multipart/form-data' } },
  );
}

/**
 * 导出流程定义（返回 DefJson 文本，成功后由页面自行提示，故不用 postWithMsg）
 * @param id id
 * @returns blob
 */
export function workflowDefinitionExport(id: ID) {
  return runtime.http.post<Blob>(
    `/workflow/definition/exportDef/${id}`,
    {},
    {
      responseType: 'blob',
      isTransformResponse: false,
    },
  );
}

/**
 * 设计态模拟运行（只读 dry-run）
 * @param id 定义 id
 * @param variables 模拟变量
 */
export interface WorkflowSimulationUser {
  nickName?: null | string;
  userId: number | string;
}

export interface WorkflowSimulationStep {
  action?: null | string;
  approvers?: WorkflowSimulationUser[];
  condition?: null | string;
  nodeCode?: null | string;
  nodeKind?: null | string;
  nodeName?: null | string;
  warning?: null | string;
}

export interface WorkflowSimulationResult {
  message?: null | string;
  steps: WorkflowSimulationStep[];
  success: boolean;
}

export function workflowDefinitionSimulate(
  id: ID,
  variables: Record<string, unknown>,
) {
  return runtime.http.post<WorkflowSimulationResult>(
    `/workflow/definition/${id}/simulate`,
    { variables },
  );
}

/**
 * 激活/挂起流程定义
 * @param id 流程定义id
 * @param active 激活/挂起
 * @returns boolean
 */
export function workflowDefinitionActive(id: ID, active: boolean) {
  return runtime.http.putWithMsg<boolean>(
    `/workflow/definition/active/${id}?active=${active}`,
  );
}
