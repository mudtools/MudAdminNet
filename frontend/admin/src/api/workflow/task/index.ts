import type { ID, IDS, PageQuery, PageResult } from '@/api/common';

import type {
  BackProcessReqData,
  BatchApproveReqData,
  BatchApproveResult,
  CompleteTaskReqData,
  FlowHisTaskInfo,
  FlowStartContextVo,
  FlowTaskInfo,
  NextNodeInfo,
  StartWorkFlowReqData,
  TaskOperationData,
  TaskOperationType,
  WorkflowWriteMeta,
} from './model';

import { runtime } from '@/runtime';

function toWriteConfig(meta?: WorkflowWriteMeta) {
  if (!meta) return undefined;
  return {
    idempotencyKey: meta.idempotencyKey,
    ...(meta.expectedVersion === undefined
      ? {}
      : { expectedVersion: meta.expectedVersion }),
  };
}

export function getStartContext(flowCode: string) {
  return runtime.http.get<FlowStartContextVo>(
    `/workflow/task/startContext/${encodeURIComponent(flowCode)}`,
  );
}

/**
 * 启动任务
 * @param data
 */
export function startWorkFlow(
  data: StartWorkFlowReqData,
  meta?: WorkflowWriteMeta,
) {
  return meta
    ? runtime.http.post<{
        processInstanceId: string;
        taskId: string;
      }>('/workflow/task/startWorkFlow', data, toWriteConfig(meta))
    : runtime.http.post<{
        processInstanceId: string;
        taskId: string;
      }>('/workflow/task/startWorkFlow', data);
}

/**
 * 办理任务
 * @param data
 * @param meta 幂等键与期望版本
 */
export function completeTask(
  data: CompleteTaskReqData,
  meta?: WorkflowWriteMeta,
) {
  return meta
    ? runtime.http.postWithMsg<void>(
        '/workflow/task/completeTask',
        data,
        toWriteConfig(meta),
      )
    : runtime.http.postWithMsg<void>('/workflow/task/completeTask', data);
}

/**
 * 批量审批（逐条独立事务，失败项在返回值中列出，成功项已提交）
 * @param data taskIds 为待办任务 id 集合；message 统一写入每条办理意见
 */
export function batchApprove(data: BatchApproveReqData) {
  return runtime.http.post<BatchApproveResult>(
    '/workflow/task/batchApprove',
    data,
  );
}

/**
 * 查询当前用户的待办任务
 * @param params
 */
export function pageByTaskWait(params?: PageQuery) {
  return runtime.http.get<PageResult<FlowTaskInfo>>(
    '/workflow/task/pageByTaskWait',
    { params },
  );
}

/**
 * 查询当前用户的已办任务
 * @param params
 */
export function pageByTaskFinish(params?: PageQuery) {
  return runtime.http.get<PageResult<FlowHisTaskInfo>>(
    '/workflow/task/pageByTaskFinish',
    { params },
  );
}

/**
 * 查询所有待办任务
 * @param params
 */
export function pageByAllTaskWait(params?: PageQuery) {
  return runtime.http.get<PageResult<FlowTaskInfo>>(
    '/workflow/task/pageByAllTaskWait',
    { params },
  );
}

/**
 * 查询已办任务
 * @param params
 */
export function pageByAllTaskFinish(params?: PageQuery) {
  return runtime.http.get<PageResult<FlowHisTaskInfo>>(
    '/workflow/task/pageByAllTaskFinish',
    { params },
  );
}

/**
 * 查询当前用户的抄送
 * @param params
 */
export function pageByTaskCopy(params?: PageQuery) {
  return runtime.http.get<PageResult<FlowTaskInfo>>(
    '/workflow/task/pageByTaskCopy',
    { params },
  );
}

/**
 * 根据taskId查询代表任务
 * @param taskId 任务id
 * @returns info
 */
export function getTaskByTaskId(taskId: string) {
  return runtime.http.get<FlowTaskInfo>(`/workflow/task/getTask/${taskId}`);
}

/**
 * 终止任务
 */
export function terminationTask(data: { comment?: string; taskId: string }) {
  return runtime.http.postWithMsg<void>('/workflow/task/terminationTask', data);
}

/**
 * 任务操作
 * @param taskOperationData 参数
 * @param taskOperation 操作类型，委派 delegateTask、转办 transferTask、加签 addSignature、减签 reductionSignature
 */
export function taskOperation(
  taskOperationData: TaskOperationData,
  taskOperation: TaskOperationType,
  meta?: WorkflowWriteMeta,
) {
  const path = `/workflow/task/taskOperation/${taskOperation}`;
  return meta
    ? runtime.http.postWithMsg<void>(
        path,
        taskOperationData,
        toWriteConfig(meta),
      )
    : runtime.http.postWithMsg<void>(path, taskOperationData);
}

/**
 * 修改任务办理人
 * @param taskIdList 任务id
 * @param userId 办理人id
 */
export function updateAssignee(taskIdList: IDS, userId: ID) {
  return runtime.http.putWithMsg<void>(
    `/workflow/task/updateAssignee/${userId}`,
    taskIdList,
  );
}

/**
 * 驳回审批
 * @param data 参数
 */
export function backProcess(
  data: BackProcessReqData,
  meta?: WorkflowWriteMeta,
) {
  return meta
    ? runtime.http.postWithMsg<void>(
        '/workflow/task/backProcess',
        data,
        toWriteConfig(meta),
      )
    : runtime.http.postWithMsg<void>('/workflow/task/backProcess', data);
}

/**
 * 认领候选池任务（节点无人可审、兜底为 candidate 时生成的无办理人待办）
 * @param taskId 任务id
 * @param meta 幂等键与期望版本
 */
export function claimTask(taskId: ID, meta?: WorkflowWriteMeta) {
  const path = `/workflow/task/claimTask/${taskId}`;
  return meta
    ? runtime.http.postWithMsg<boolean>(path, undefined, toWriteConfig(meta))
    : runtime.http.postWithMsg<boolean>(path);
}

/**
 * 标记抄送已读（仅本人接收行生效，重复标记幂等）
 * @param hisTaskId 抄送列表行 id（历史任务 id）
 */
export function markCcRead(hisTaskId: ID) {
  return runtime.http.postWithMsg<boolean>(
    `/workflow/task/ccRead/${hisTaskId}`,
  );
}

/**
 * 拿回（撤回自己刚办结的任务，流程回到该节点重新待办）
 * @param data hisTaskId 为「已办」列表行 id；后续节点已办理时后端拒绝
 */
export function takeBack(data: { hisTaskId: string; message?: string }) {
  return runtime.http.postWithMsg<void>('/workflow/task/takeBack', data);
}

/**
 * 催办（向当前待办办理人发站内信）
 * @param data taskIdList 为待办任务 id 集合；message 缺省时后端用默认文案
 * @returns 实际通知人数
 */
export function urgeTask(data: { message?: string; taskIdList: string[] }) {
  return runtime.http.post<number>('/workflow/task/urgeTask', data);
}

/**
 * 获取可驳回节点
 * @param taskId 任务ID
 * @param nodeCode 当前节点编码
 */
export function getBackTaskNode(taskId: string, nodeCode: string) {
  return runtime.http.get<{ nodeCode: string; nodeName: string }[]>(
    `/workflow/task/getBackTaskNode/${taskId}/${nodeCode}`,
  );
}

/**
 * 获取强制跳转的目标节点（当前定义内除当前节点外的审批节点）
 * @param taskId 任务ID
 */
export function getJumpTaskNode(taskId: ID) {
  return runtime.http.get<{ nodeCode: string; nodeName: string }[]>(
    `/workflow/task/getJumpTaskNode/${taskId}`,
  );
}

/**
 * 强制跳转到指定审批节点（管理员干预：作废当前待办，目标节点重新生成待办）
 * @param data taskId 当前待办；nodeCode 目标节点；message 跳转原因
 */
export function jumpTask(data: {
  message?: string;
  nodeCode: string;
  taskId: ID;
}) {
  return runtime.http.postWithMsg<boolean>('/workflow/task/jump', data);
}

/** 任务办理人（后端 WorkflowTaskUserVo） */
export interface WorkflowTaskUser {
  userId: string;
  nickName?: null | string;
}

/**
 * 获取当前任务的所有办理人
 * @param taskId 任务id
 */
export function currentTaskAllUser(taskId: ID) {
  return runtime.http.get<WorkflowTaskUser[]>(
    `/workflow/task/currentTaskAllUser/${taskId}`,
  );
}

/**
 * 获取下一节点
 * @param data data
 * @param data.taskId taskId
 * @returns NextNodeInfo
 */
export function getNextNodeList(data: {
  taskId: string;
  variables?: Record<string, any>;
}) {
  return runtime.http.post<NextNodeInfo[]>(
    '/workflow/task/getNextNodeList',
    data,
  );
}
