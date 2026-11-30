import type { DefJson } from '@mud/contracts/workflow';

import type {
  BackProcessReqData,
  CompleteTaskReqData,
  ExecuteHandleBody,
  ExecuteHandleQuery,
  FlowInfoResponse,
  FlowInstanceInfo,
  FlowTaskInfo,
  LeaveFormData,
  LeaveVO,
  NextNodeInfo,
  StartableDefinition,
  StartWorkFlowReqData,
  TaskOperationData,
  WorkflowDictOption,
  WorkflowDirectoryUser,
  WorkflowExecutionForm,
  WorkflowFormLoadSource,
  WorkflowFormUploadResult,
  WorkflowHandlerInfo,
  WorkflowHandlerQuery,
  WorkflowOnlineStartRequest,
  WorkflowOnlineStartResult,
  WorkflowPageQuery,
  WorkflowPageResult,
  WorkflowRemoteOptionItem,
  WorkflowRemoteOptionSource,
  WorkflowStartContext,
  WorkflowStartResult,
  WorkflowUserQuery,
  WorkflowWriteMeta,
} from '../core/index.js';

export interface WorkflowAttachment {
  name: string;
  url: string;
}

export interface WorkflowNextNodeQuery {
  taskId: number | string;
  nodeCode?: string;
}

/**
 * 组合根负责把现有业务 API 适配为 Promise 接口。
 * 共享视图不依赖 alova/client、应用 HTTP 模块或具体请求实现。
 */
export interface WorkflowTaskApi {
  completeTask(
    data: CompleteTaskReqData,
    meta?: WorkflowWriteMeta,
  ): Promise<unknown>;
  executeHandle(
    query: ExecuteHandleQuery,
    body: ExecuteHandleBody,
    meta?: WorkflowWriteMeta,
  ): Promise<unknown>;
  flowInfo(businessId: string): Promise<FlowInfoResponse>;
  getBackNodes(
    taskId: number | string,
    nodeCode?: string,
  ): Promise<NextNodeInfo[]>;
  getInstanceByBusinessId(businessId: string): Promise<FlowInstanceInfo>;
  getNextNodes(data: WorkflowNextNodeQuery): Promise<NextNodeInfo[]>;
  getTask(taskId: number | string): Promise<FlowTaskInfo | null>;
  loadForm(
    source: WorkflowFormLoadSource,
    id: number | string,
  ): Promise<null | WorkflowExecutionForm>;
  markCcRead(hisTaskId: number | string): Promise<unknown>;
  pageCopies(
    params: WorkflowPageQuery,
  ): Promise<WorkflowPageResult<FlowTaskInfo>>;
  pageFinished(
    params: WorkflowPageQuery,
  ): Promise<WorkflowPageResult<FlowTaskInfo>>;
  pageInstances(
    params: WorkflowPageQuery,
  ): Promise<WorkflowPageResult<FlowInstanceInfo>>;
  pageWaiting(
    params: WorkflowPageQuery,
  ): Promise<WorkflowPageResult<FlowTaskInfo>>;
  rejectTask(
    data: BackProcessReqData,
    meta?: WorkflowWriteMeta,
  ): Promise<unknown>;
  startContext(flowCode: string): Promise<WorkflowStartContext>;
  startWorkflow(data: StartWorkFlowReqData): Promise<WorkflowStartResult>;
  transferTask(
    data: TaskOperationData,
    meta?: WorkflowWriteMeta,
  ): Promise<unknown>;
  claimTask(
    taskId: number | string,
    meta?: WorkflowWriteMeta,
  ): Promise<unknown>;
}

export interface WorkflowLeaveApi {
  add(data: LeaveFormData): Promise<LeaveVO>;
  get(id: number | string): Promise<LeaveVO>;
  list(params: WorkflowPageQuery): Promise<WorkflowPageResult<LeaveVO>>;
  remove(id: number | string): Promise<unknown>;
  update(data: LeaveFormData): Promise<LeaveVO>;
}

export interface WorkflowDirectoryApi {
  listUsers(
    params: WorkflowUserQuery,
  ): Promise<WorkflowPageResult<WorkflowDirectoryUser>>;
  resolveAttachments?(fileIds: string[]): Promise<WorkflowAttachment[]>;
  uploadFiles?(files: File[]): Promise<string[]>;
}

export interface WorkflowStartApi {
  list(): Promise<StartableDefinition[]>;
  loadOnlineForm(definitionId: string): Promise<null | WorkflowExecutionForm>;
  startOnline(
    data: WorkflowOnlineStartRequest,
  ): Promise<WorkflowOnlineStartResult>;
  /** 发起前流程预览：只读脱敏 DefJson。 */
  preview(definitionId: string): Promise<DefJson>;
}

/** 表单自定义控件所需的运行期能力，由各应用组合根适配。 */
export interface WorkflowFormRuntimeApi {
  listDictOptions(dictType: string): Promise<WorkflowDictOption[]>;
  listOptionSources(): Promise<WorkflowRemoteOptionSource[]>;
  listOptions(sourceKey: string): Promise<WorkflowRemoteOptionItem[]>;
  searchHandlers(query: WorkflowHandlerQuery): Promise<WorkflowHandlerInfo[]>;
  resolveHandlers(storageIds: string[]): Promise<WorkflowHandlerInfo[]>;
  upload(file: File): Promise<WorkflowFormUploadResult>;
}

export interface WorkflowApiResolver {
  directory: WorkflowDirectoryApi;
  form: WorkflowFormRuntimeApi;
  leave?: WorkflowLeaveApi;
  start: WorkflowStartApi;
  task: WorkflowTaskApi;
}

export interface WorkflowViewContext {
  api: WorkflowApiResolver;
  hasAccess: (codes: string[]) => boolean;
  /** 草稿、使用记录等浏览器存储的命名空间，避免管理端与业务端互相覆盖。 */
  namespace?: string;
  /**
   * 任务列表跳转（宿主注入）：管理端未注册业务端路由，不注入；
   * 共享包因此不出现任何业务端路由字面量。
   */
  openTaskList?: (kind: WorkflowTaskListKind) => void;
}

export type WorkflowTaskListKind = 'copy' | 'finished' | 'started' | 'waiting';

/** 兼容发起流程请求的类型命名。 */
export type WorkflowStartRequest = StartWorkFlowReqData;
