import type { ID } from '@/api/common';

import type {
  DefJson,
  DictVo,
  ExecuteHandleBody,
  ExecuteHandleQuery,
  FlowExecuteVo,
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
  return alovaInstance.postWithMsg<void>('/workflow/designer/save-json', data, {
    headers: { onlyNodeSkip: String(onlyNodeSkip) },
  });
}

/**
 * 查询新建流程定义（含分类树/表单路径树）
 */
export function queryDef() {
  return alovaInstance.get<DefJson>('/workflow/designer/query-def');
}

/**
 * 按 id 查询流程定义 JSON
 * @param id 流程定义 id
 */
export function queryDefById(id: ID) {
  return alovaInstance.get<DefJson>(`/workflow/designer/query-def/${id}`);
}

/**
 * 查询流程图（含实例状态/三态色/悬浮提示）
 * @param id 流程实例 id
 */
export function queryFlowChart(id: ID) {
  return alovaInstance.get<DefJson>(
    `/workflow/designer/query-flow-chart/${id}`,
  );
}

/**
 * 办理人类型列表（用户/角色/部门/岗位/SpEL表达式）
 */
export function handlerType() {
  return alovaInstance.get<string[]>('/workflow/designer/handler-type');
}

/**
 * 办理人分页查询（含左侧部门树）
 * @param params 查询参数
 */
export function handlerResult(params: HandlerQueryBo) {
  return alovaInstance.get<HandlerSelectVo>(
    '/workflow/designer/handler-result',
    {
      params,
    },
  );
}

/**
 * 办理人名称回显
 * @param storageIds 入库主键列表
 */
export function handlerFeedback(storageIds: string[]) {
  return alovaInstance.get<HandlerFeedBackVo[]>(
    '/workflow/designer/handler-feedback',
    {
      params: { storageIds },
    },
  );
}

/**
 * 办理人类型字典（含子项）
 */
export function handlerDict() {
  return alovaInstance.get<DictVo[]>('/workflow/designer/handler-dict');
}

/**
 * 节点扩展属性页签
 */
export function nodeExt() {
  return alovaInstance.get<NodeExtVo[]>('/workflow/designer/node-ext');
}

/**
 * 监听器列表
 */
export function listenerList() {
  return alovaInstance.get<ListenerVo[]>('/workflow/designer/listener-list');
}

/**
 * 办理页加载表单与数据
 *
 * 在线表单专用：节点 formCustom=Y 时由审批面板调用；业务表单走 flowInfo。
 * @param taskId 任务 id
 */
export function executeLoad(taskId: ID) {
  return alovaInstance.get<FlowExecuteVo>(
    `/workflow/designer/execute/load/${taskId}`,
  );
}

/**
 * 历史办理页加载表单与数据
 * @param hisTaskId 历史任务 id
 */
export function executeHisLoad(hisTaskId: ID) {
  return alovaInstance.get<FlowExecuteVo>(
    `/workflow/designer/execute/hisLoad/${hisTaskId}`,
  );
}

/**
 * 实例只读表单与数据（我发起的/实例详情；后端校验参与人归属）
 * @param instanceId 流程实例 id
 */
export function executeInstance(instanceId: ID) {
  return alovaInstance.get<FlowExecuteVo>(
    `/workflow/designer/execute/instance/${instanceId}`,
  );
}

/**
 * 办理执行（query 传任务与跳转参数，body 传表单数据与办理扩展）
 *
 * 注意：在线表单必须走本端点（数据落 variables.formData），业务表单走 completeTask。
 * @param query taskId/skipType/message/nodeCode
 * @param body 表单数据 + 附件/抄送/下一步办理人
 */
export function executeHandle(
  query: ExecuteHandleQuery,
  body?: ExecuteHandleBody,
) {
  return alovaInstance.postWithMsg<void>(
    '/workflow/designer/execute/handle',
    body ?? {},
    { params: query },
  );
}
