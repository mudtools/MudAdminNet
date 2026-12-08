import type {
  FlowFormVo,
  FlowHisTaskInfo,
  WorkflowItemBase,
} from '@mud/contracts/workflow';

/** 运行态请求的通用分页结果，待主控提升到 @mud/contracts/workflow。 */
export interface WorkflowPageResult<T> {
  rows: T[];
  total: number;
}

export interface WorkflowPageQuery {
  isAsc?: string;
  orderByColumn?: string;
  pageNum?: number;
  pageSize?: number;
  [key: string]: unknown;
}

/** FlowTaskVo：待办、抄送与任务详情共用的运行态读模型。 */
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
  /** 任务实体版本；与流程定义 version 不同，用于 X-Expected-Version。 */
  taskVersion?: null | number;
  /** 服务端返回的失效、已处理或版本冲突原因。 */
  invalidReason?: null | string;
}

/** FlowInstanceVo：流程实例详情与“我的申请”列表。 */
export interface FlowInstanceInfo extends WorkflowItemBase {
  nodeType: number;
  delFlag?: null | string;
  activityStatus: number;
  formName?: null | string;
  variable?: null | string;
  ext?: null | string;
  currentTaskIds: string[];
}

export type WorkflowListItem =
  FlowHisTaskInfo | FlowInstanceInfo | FlowTaskInfo;

export interface FlowInfoResponse {
  instanceId: string;
  list: FlowHisTaskInfo[];
}

export type WorkflowTaskPanel = 'copies' | 'finished' | 'instances' | 'waiting';

export type WorkflowFormLoadSource = 'history' | 'instance' | 'task';

export interface WorkflowExecutionForm {
  form?: FlowFormVo | null;
  data?: unknown;
  nodeKind?: string;
  fieldPermissions?: null | Record<string, string> | string;
}

export interface CompleteTaskReqData {
  taskId: number | string;
  skipType?: 'PASS' | 'REJECT';
  targetNodeCode?: string;
  message?: string;
  variables?: Record<string, unknown>;
  fileId?: string;
  flowCopyList?: { userId: string; userName: string }[];
  assigneeMap?: Record<string, string>;
  messageType?: string[];
  notice?: string;
}

export interface BackProcessReqData {
  taskId: number | string;
  nodeCode?: string;
  message?: string;
  fileId?: string;
}

export interface WorkflowStartContext {
  definitionId: number | string;
  designRevision: string;
  flowCode: string;
}

export interface StartWorkFlowReqData {
  businessId?: number | string;
  /** 存在时优先于 flowCode；雪花 ID 必须保持字符串。 */
  definitionId?: number | string;
  /** 发起页加载到的设计修订号；存在时服务端据此做并发校验。 */
  expectedRevision?: string;
  flowCode?: string;
  variables: Record<string, unknown>;
  businessCode?: string;
  businessTitle?: string;
}

export interface TaskOperationData {
  message?: string;
  taskId: number | string;
  userId?: number | string;
  userIds?: (number | string)[];
}

export type TaskOperationType =
  'addSignature' | 'delegateTask' | 'reductionSignature' | 'transferTask';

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

export interface ExecuteHandleQuery {
  taskId: string;
  skipType?: 'PASS' | 'REJECT';
  message?: string;
  nodeCode?: string;
}

export interface ExecuteHandleBody {
  formData?: Record<string, unknown>;
  fileId?: string;
  flowCopyList?: { userId: string; userName?: string }[];
  assigneeMap?: Record<string, string>;
  messageType?: string[];
  notice?: string;
}

export interface WorkflowStartResult {
  taskId: string;
  instanceId?: string;
  message?: string;
}

/** 可发起定义：在线表单与业务表单共用，雪花 ID 均为字符串。 */
export interface StartableDefinition {
  definitionId: string;
  flowCode?: null | string;
  flowName?: null | string;
  /** 流程分类 id（既有字段，字符串雪花）；分组/Tab 的真源。 */
  category?: null | string;
  /** 流程分类名称，由后端 [Translation] 回填。 */
  categoryName?: null | string;
  version?: null | string;
  formId?: null | string;
  formName?: null | string;
  /** 在线表单的精确版本 id；业务表单为 "0"。 */
  formVersionId?: null | string;
  /** 0=在线表单，1=业务表单。 */
  formType: number;
  formPath?: null | string;
  /** 展示元数据（设计器「发起页展示」配置）：Iconify 图标名、主题色、说明。 */
  icon?: null | string;
  color?: null | string;
  description?: null | string;
  /** 列表加载时的设计修订号；提交必须使用详情返回的 startContext.designRevision。 */
  designRevision?: null | string;
  /** 近 90 天发起次数与最近发起时间（服务端按当前用户聚合）。 */
  usageCount?: number;
  lastStartAt?: null | string;
  fieldPermissions?: null | Record<string, string> | string;
}

export interface WorkflowOnlineStartRequest {
  definitionId: string;
  /** 必填：来自详情的 form.startContext.designRevision，不是列表值。 */
  expectedRevision: string;
  businessTitle?: string;
  formData?: Record<string, unknown>;
  fileId?: string;
  flowCopyList?: { userId: string; userName?: string }[];
}

export interface WorkflowOnlineStartResult {
  instanceId: string;
  taskId?: string;
}

export interface WorkflowRemoteOptionSource {
  sourceKey: string;
}

export interface WorkflowRemoteOptionItem {
  label: string;
  value: string;
}

export interface WorkflowDictOption {
  label: string;
  value: number | string;
}

export interface WorkflowHandlerInfo {
  storageId: string;
  handlerCode?: string;
  handlerName?: null | string;
  /** 所属分组名（部门名/默认分组），用于同名区分 */
  groupName?: null | string;
}

/** 办理人分组树节点（与后端 TreeVo 对齐）。 */
export interface WorkflowHandlerGroup {
  children?: WorkflowHandlerGroup[];
  key: string;
  label: string;
}

/** 办理人分页结果：行 + 总数 + 部门树，后端已一次返回，前端不再丢弃。 */
export interface WorkflowHandlerPage {
  groups: WorkflowHandlerGroup[];
  rows: WorkflowHandlerInfo[];
  total: number;
}

export interface WorkflowHandlerQuery {
  /** 左侧部门树选中的部门 id */
  groupId?: string;
  handlerName?: string;
  handlerType?: string;
  pageNum?: number;
  pageSize?: number;
}

export interface WorkflowFormUploadResult {
  fileName?: string;
  ossId?: string;
  url?: string;
}

export interface WorkflowTaskActionResult {
  action: 'approve' | 'claim' | 'reject' | 'transfer';
  taskId: string;
}

/** 写入请求元数据不进入业务 DTO，由组合根映射为 HTTP 请求头。 */
export interface WorkflowWriteMeta {
  idempotencyKey: string;
  expectedVersion?: number;
}

export interface WorkflowDirectoryUser {
  userId: string;
  userName: string;
  nickName?: null | string;
  deptName?: null | string;
}

export interface WorkflowUserQuery extends WorkflowPageQuery {
  keyword?: string;
  userIds?: string;
}

export interface LeaveVO {
  id: number | string;
  leaveType: number | string;
  startDate: string;
  endDate: string;
  leaveDays: number;
  remark?: null | string;
  status?: null | number | string;
  applyCode?: null | string;
  createTime?: null | string;
}

export interface LeaveFormValues {
  leaveType: number | string;
  startDate: string;
  endDate: string;
  leaveDays: number;
  remark?: string;
}

export interface LeaveFormData {
  leaveType: number | string;
  startDate: string;
  endDate: string;
  leaveDays?: number | string;
  remark?: string;
  id?: number | string;
}
