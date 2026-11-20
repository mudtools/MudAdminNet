import type { ID } from '@/api/common';

import type {
  DefJson,
  DictVo,
  ExecuteHandleQuery,
  FlowExecuteVo,
  FlowFormContentBo,
  FlowFormVo,
  HandlerFeedBackVo,
  HandlerQueryBo,
  HandlerSelectVo,
  ListenerVo,
  NodeExtVo,
} from './model';

import { alovaInstance } from '@/utils/http';

/**
 * 保存流程定义 JSON
 * @param data 定义 JSON
 * @param onlyNodeSkip 仅保存节点跳转（true 时后端只更新 skip 相关数据）
 */
export function saveDesignerJson(data: DefJson, onlyNodeSkip = false) {
  return alovaInstance.postWithMsg<void>('/warm-flow/save-json', data, {
    headers: { onlyNodeSkip: String(onlyNodeSkip) },
  });
}

/**
 * 查询新建流程定义（含分类树/表单路径树）
 */
export function queryDef() {
  return alovaInstance.get<DefJson>('/warm-flow/query-def');
}

/**
 * 按 id 查询流程定义 JSON
 * @param id 流程定义 id
 */
export function queryDefById(id: ID) {
  return alovaInstance.get<DefJson>(`/warm-flow/query-def/${id}`);
}

/**
 * 查询流程图（含实例状态/三态色/悬浮提示）
 * @param id 流程实例 id
 */
export function queryFlowChart(id: ID) {
  return alovaInstance.get<DefJson>(`/warm-flow/query-flow-chart/${id}`);
}

/**
 * 办理人类型列表（用户/角色/部门/岗位/SpEL表达式）
 */
export function handlerType() {
  return alovaInstance.get<string[]>('/warm-flow/handler-type');
}

/**
 * 办理人分页查询（含左侧部门树）
 * @param params 查询参数
 */
export function handlerResult(params: HandlerQueryBo) {
  return alovaInstance.get<HandlerSelectVo>('/warm-flow/handler-result', {
    params,
  });
}

/**
 * 办理人名称回显
 * @param storageIds 入库主键列表
 */
export function handlerFeedback(storageIds: string[]) {
  return alovaInstance.get<HandlerFeedBackVo[]>('/warm-flow/handler-feedback', {
    params: { storageIds },
  });
}

/**
 * 办理人类型字典（含子项）
 */
export function handlerDict() {
  return alovaInstance.get<DictVo[]>('/warm-flow/handler-dict');
}

/**
 * 节点扩展属性页签
 */
export function nodeExt() {
  return alovaInstance.get<NodeExtVo[]>('/warm-flow/node-ext');
}

/**
 * 监听器列表
 */
export function listenerList() {
  return alovaInstance.get<ListenerVo[]>('/warm-flow/listener-list');
}

/**
 * 已发布的流程表单列表
 *
 * 在线表单专用（见 docs/workflow-bugfix-and-enhancement-plan.md §9）；当前无调用点属预期，
 * 不是死代码 —— 表单库管理页与流程设计器表单下拉都会复用它。
 */
export function publishedForm() {
  return alovaInstance.get<FlowFormVo[]>('/warm-flow/published-form');
}

/**
 * 查询表单内容
 *
 * 在线表单专用（§9）；当前无调用点属预期。
 * @param id 表单主键
 */
export function formContent(id: ID) {
  return alovaInstance.get<null | string>(`/warm-flow/form-content/${id}`);
}

/**
 * 保存表单内容
 *
 * 在线表单专用（§9）；当前无调用点属预期。
 * @param data id + formContent
 */
export function saveFormContent(data: FlowFormContentBo) {
  return alovaInstance.postWithMsg<void>('/warm-flow/form-content', data);
}

/**
 * 办理页加载表单与数据
 *
 * 在线表单专用（§9）；当前无调用点属预期。
 * @param taskId 任务 id
 */
export function executeLoad(taskId: ID) {
  return alovaInstance.get<FlowExecuteVo>(`/warm-flow/execute/load/${taskId}`);
}

/**
 * 历史办理页加载表单与数据
 *
 * 在线表单专用（§9）；当前无调用点属预期。
 * @param hisTaskId 历史任务 id
 */
export function executeHisLoad(hisTaskId: ID) {
  return alovaInstance.get<FlowExecuteVo>(
    `/warm-flow/execute/hisLoad/${hisTaskId}`,
  );
}

/**
 * 办理执行（query 传任务与跳转参数，body 传表单数据）
 *
 * 在线表单专用（§9）；当前无调用点属预期。
 * 注意：在线表单必须走本端点（数据落 variables.formData），业务表单走 completeTask。
 * @param query taskId/skipType/message/nodeCode
 * @param formData 表单数据
 */
export function executeHandle(
  query: ExecuteHandleQuery,
  formData?: Record<string, any>,
) {
  return alovaInstance.postWithMsg<void>(
    '/warm-flow/execute/handle',
    formData ?? {},
    { params: query },
  );
}
