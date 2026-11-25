import type { FlowInstanceInfo } from '../instance/model';

/** 流程任务、历史任务、实例读模型按后端 DTO 分开，避免把其他端点的字段混入列表类型。 */

interface WorkflowItemBase {
  id: string;
  createTime?: null | string;
  updateTime?: null | string;
  definitionId: string;
  flowName?: null | string;
  businessId?: null | string;
  nodeCode?: null | string;
  nodeName?: null | string;
  nodeType: null | number;
  formCustom?: null | string;
  formPath?: null | string;
  flowCode?: null | string;
  version?: null | string;
  flowStatus?: null | string;
  flowStatusName?: null | string;
  category?: null | string;
  categoryName?: null | string;
  createBy?: null | string;
  createByName?: null | string;
  businessCode?: null | string;
  businessTitle?: null | string;
}

/** FlowTaskVo：待办、抄送与任务详情。 */
export interface FlowTaskInfo extends WorkflowItemBase {
  instanceId: string;
  nodeKind?: null | string;
  type?: null | string;
  assigneeIds?: null | string;
  assigneeNames?: null | string;
  processedBy?: null | string;
  processedByName?: null | string;
  nodeRatio?: null | string;
  buttonList?: null | string[];
  copyList?: null | { userId: string }[];
  varList?: null | Record<string, string>;
  applyNode: boolean;
  claimable: boolean;
  ccUnread: boolean;
}

/** FlowHisTaskVo：已办列表与办理轨迹。 */
export interface FlowHisTaskInfo extends WorkflowItemBase {
  instanceId: string;
  taskId: string;
  cooperateType?: null | string;
  cooperateTypeName?: null | string;
  targetNodeCode?: null | string;
  targetNodeName?: null | string;
  approver?: null | string;
  approverName?: null | string;
  collaborator?: null | string;
  skipType?: null | string;
  flowTaskStatus?: null | string;
  message?: null | string;
  ext?: null | string;
  runDuration?: null | string;
  fieldChanges?: FlowFieldChange[] | null;
}

/** 办理留痕字段变更（后端已格式化为展示文本）。 */
export interface FlowFieldChange {
  field: string;
  label: string;
  oldValue: null | string;
  newValue: null | string;
}

/** 三个列表共用的卡片数据形状；端点返回值仍使用各自精确类型。 */
export type WorkflowListItem =
  FlowHisTaskInfo | FlowInstanceInfo | FlowTaskInfo;

/** 兼容既有任务页面命名；仅指 FlowTaskVo。 */
export type TaskInfo = FlowTaskInfo;

export interface CompleteTaskReqData {
  taskId: ID;
  skipType?: 'PASS' | 'REJECT';
  targetNodeCode?: string;
  message?: string;
  variables?: Record<string, any>;
  fileId?: string;
  flowCopyList?: { userId: string; userName: string }[];
  assigneeMap?: Record<string, string>;
  messageType?: string[];
  notice?: string;
}

/** 业务驳回端点入参，与 FlowBackProcessBo 一致。 */
export interface BackProcessReqData {
  taskId: ID;
  nodeCode?: string;
  message?: string;
  fileId?: string;
}

/** 批量审批入参：逐条通过，失败项不影响成功项 */
export interface BatchApproveReqData {
  taskIds: ID[];
  message?: string;
}

/** 批量审批结果：成功条数 + 失败明细 */
export interface BatchApproveResult {
  successCount: number;
  failures: {
    nodeName?: string;
    reason: string;
    taskId: string;
  }[];
}

export interface StartWorkFlowReqData {
  businessId?: ID;
  flowCode: string;
  variables: Record<string, any>;
  businessCode?: string;
  businessTitle?: string;
}

export interface TaskOperationData {
  message?: string;
  taskId: ID;
  userId?: ID;
  userIds?: IDS;
}

export type TaskOperationType =
  'addSignature' | 'delegateTask' | 'reductionSignature' | 'transferTask';

/** WorkflowNodeVo：下一节点和可驳回节点。 */
export interface NextNodeInfo {
  nodeCode?: null | string;
  nodeName?: null | string;
  nodeType: number;
  permissionFlag?: null | string;
  nodeRatio?: null | string;
  anyNodeSkip?: null | string;
  formCustom?: null | string;
  formPath?: null | string;
  ext?: null | string;
}
