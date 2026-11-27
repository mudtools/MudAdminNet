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
  StartWorkFlowReqData,
  TaskOperationData,
  WorkflowDirectoryUser,
  WorkflowExecutionForm,
  WorkflowFormLoadSource,
  WorkflowPageQuery,
  WorkflowPageResult,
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

export interface WorkflowApiResolver {
  directory: WorkflowDirectoryApi;
  leave?: WorkflowLeaveApi;
  task: WorkflowTaskApi;
}

export interface WorkflowViewContext {
  api: WorkflowApiResolver;
  hasAccess: (codes: string[]) => boolean;
}

/** 兼容发起流程请求的类型命名。 */
export type WorkflowStartRequest = StartWorkFlowReqData;
