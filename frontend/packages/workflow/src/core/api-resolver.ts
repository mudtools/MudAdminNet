import type { DictData } from '@mud/contracts';
import type { DefJson, FlowFormVo } from '@mud/contracts/workflow';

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
  WorkflowHandlerGroup,
  WorkflowHandlerInfo,
  WorkflowHandlerPage,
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
} from './runtime-types.js';

import { ContentTypeEnum } from '@mud/contracts/http';

/** 用户选项响应行：雪花 ID 可能是数字或字符串，统一收敛为字符串。 */
interface WorkflowDirectoryUserRow {
  deptId?: null | number | string;
  nickName?: null | string;
  userId: number | string;
  userName: string;
}

interface WorkflowHandlerRow {
  groupName?: null | string;
  handlerCode?: string;
  handlerName?: null | string;
  storageId?: string;
}

interface WorkflowHandlerTreeNode {
  children?: WorkflowHandlerTreeNode[];
  id?: null | number | string;
  name?: null | string;
}

interface WorkflowHandlerResultRaw {
  handlerAuths?: { rows?: WorkflowHandlerRow[]; total?: number };
  treeSelections?: WorkflowHandlerTreeNode[];
}

interface WorkflowStartResponse {
  processInstanceId?: string;
  taskId?: null | string;
}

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
  searchHandlers(query: WorkflowHandlerQuery): Promise<WorkflowHandlerPage>;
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

/**
 * 请求配置窄接口：只声明工作流端点实际使用的字段，
 * 与两端 runtime.http（alova）的调用签名保持结构兼容。
 */
export interface WorkflowHttpRequestConfig {
  headers?: Record<string, string>;
  /** 幂等键：由 runtime.http 写入 Idempotency-Key。 */
  idempotencyKey?: string;
  /** 期望版本：由 runtime.http 写入 X-Expected-Version。 */
  expectedVersion?: number;
  params?: unknown;
  timeout?: number;
}

/**
 * 请求客户端窄接口。
 * 两端注入各自的 runtime.http，共享包不感知具体 HTTP 实现与拦截器。
 */
export interface WorkflowHttpClient {
  delete<T = unknown>(
    url: string,
    data?: unknown,
    config?: WorkflowHttpRequestConfig,
  ): PromiseLike<T>;
  get<T = unknown>(
    url: string,
    config?: WorkflowHttpRequestConfig,
  ): PromiseLike<T>;
  post<T = unknown>(
    url: string,
    data?: unknown,
    config?: WorkflowHttpRequestConfig,
  ): PromiseLike<T>;
  put<T = unknown>(
    url: string,
    data?: unknown,
    config?: WorkflowHttpRequestConfig,
  ): PromiseLike<T>;
}

/** 字典选项缓存端口：业务端注入进程内 Map，管理端可省略。 */
export interface WorkflowDictOptionCache {
  delete(dictType: string): unknown;
  get(dictType: string): Promise<WorkflowDictOption[]> | undefined;
  set(dictType: string, request: Promise<WorkflowDictOption[]>): unknown;
}

export interface WorkflowApiResolverOptions {
  /** 请求客户端：两端注入 runtime.http。 */
  client: WorkflowHttpClient;
  /** 字典选项缓存：业务端注入避免重复请求；不注入则不缓存。 */
  dictCache?: WorkflowDictOptionCache;
  /** 请假示例属于业务端业务表单能力：不注入即不暴露 leave。 */
  leave?: boolean;
}

function toId(id: number | string): string {
  return String(id);
}

/** 后端 TreeVo（id/name/children）转契约分组节点。 */
function toHandlerGroups(
  nodes?: WorkflowHandlerTreeNode[],
): WorkflowHandlerGroup[] {
  return (nodes ?? []).map((node) => ({
    children:
      node.children && node.children.length > 0
        ? toHandlerGroups(node.children)
        : undefined,
    key: String(node.id ?? ''),
    label: node.name ?? String(node.id ?? ''),
  }));
}

function createWriteConfig(
  meta?: WorkflowWriteMeta,
): WorkflowHttpRequestConfig {
  if (!meta) return {};

  // runtime.http 将这两个配置分别写入 Idempotency-Key 与 X-Expected-Version。
  return {
    idempotencyKey: meta.idempotencyKey,
    ...(meta.expectedVersion === undefined
      ? {}
      : { expectedVersion: meta.expectedVersion }),
  };
}

function normalizeLeaveData(data: LeaveFormData): LeaveFormData {
  return data.id === undefined ? data : { ...data, id: toId(data.id) };
}

/**
 * 按注入的客户端与可选能力构造工作流 API 解析器。
 * 两端差异（字典缓存、请假示例能力）全部由 options 表达，共享实现不做端判断。
 */
export function createWorkflowApiResolver(
  options: WorkflowApiResolverOptions,
): WorkflowApiResolver {
  const { client, dictCache } = options;

  async function getTask(
    taskId: number | string,
  ): Promise<FlowTaskInfo | null> {
    return client.get<FlowTaskInfo>(
      `/workflow/task/getTask/${encodeURIComponent(toId(taskId))}`,
    );
  }

  const directory: WorkflowDirectoryApi = {
    async uploadFiles(files) {
      return Promise.all(
        files.map(async (file) => {
          const body = new FormData();
          body.append('file', file);
          const result = await client.post<{ ossId?: null | string }>(
            '/workflow/form/upload',
            body,
            {
              headers: { 'Content-Type': ContentTypeEnum.FORM_DATA },
              timeout: 60_000,
            },
          );
          if (!result.ossId) {
            throw new Error(`附件「${file.name}」上传响应缺少文件 ID。`);
          }
          return String(result.ossId);
        }),
      );
    },

    async listUsers(params) {
      const page = await client.get<{
        rows: WorkflowDirectoryUserRow[];
        total: number;
      }>('/workflow/designer/user-options', { params });

      return {
        rows: page.rows.map((user) => {
          if (user.userId === undefined || user.userId === null) {
            throw new Error('用户列表响应缺少用户 ID。');
          }
          return {
            userId: toId(user.userId),
            userName: user.userName,
            nickName: user.nickName,
            deptId: user.deptId == null ? undefined : toId(user.deptId),
          };
        }),
        total: page.total,
      };
    },
  };

  const start: WorkflowStartApi = {
    async list() {
      const rows = await client.get<StartableDefinition[]>(
        '/workflow/form/startable',
      );
      return rows.map((row) => ({
        ...row,
        definitionId: toId(row.definitionId),
        formId: row.formId == null ? row.formId : toId(row.formId),
      }));
    },

    async loadOnlineForm(definitionId) {
      const form = await client.get<FlowFormVo>(
        `/workflow/form/startable/${encodeURIComponent(definitionId)}`,
      );
      return { form };
    },

    async startOnline(data) {
      const result = await client.post<WorkflowStartResponse>(
        '/workflow/form/start',
        {
          ...data,
          definitionId: toId(data.definitionId),
        },
      );
      if (
        result.processInstanceId === undefined ||
        result.processInstanceId === null
      ) {
        throw new Error('发起流程响应缺少实例 ID。');
      }
      return {
        instanceId: toId(result.processInstanceId),
        ...(result.taskId == null ? {} : { taskId: toId(result.taskId) }),
      };
    },

    async preview(definitionId) {
      return client.get<DefJson>(
        `/workflow/form/startable/${encodeURIComponent(definitionId)}/preview`,
      );
    },
  };

  const form: WorkflowFormRuntimeApi = {
    async listDictOptions(dictType) {
      const load = async (): Promise<WorkflowDictOption[]> => {
        const rows = await client.get<DictData[]>(
          `/system/dict/data/type/${encodeURIComponent(dictType)}`,
        );
        return rows.map((row): WorkflowDictOption => ({
          label: row.dictLabel,
          value: row.dictValue,
        }));
      };

      if (!dictCache) {
        return load();
      }

      let request = dictCache.get(dictType);
      if (!request) {
        request = load();
        dictCache.set(dictType, request);
        void request.catch(() => dictCache.delete(dictType));
      }
      return request;
    },

    async listOptionSources() {
      return client.get<WorkflowRemoteOptionSource[]>('/workflow/form/options');
    },

    async listOptions(sourceKey) {
      return client.get<WorkflowRemoteOptionItem[]>(
        `/workflow/form/options/${encodeURIComponent(sourceKey)}`,
      );
    },

    async searchHandlers(query): Promise<WorkflowHandlerPage> {
      const result = await client.get<WorkflowHandlerResultRaw>(
        '/workflow/designer/handler-result',
        { params: query },
      );
      return {
        groups: toHandlerGroups(result.treeSelections),
        rows: (result.handlerAuths?.rows ?? [])
          .filter((row): row is WorkflowHandlerRow & { storageId: string } =>
            Boolean(row.storageId),
          )
          .map((row) => ({
            storageId: toId(row.storageId),
            groupName: row.groupName ?? undefined,
            handlerCode: row.handlerCode,
            handlerName: row.handlerName,
          })),
        total: result.handlerAuths?.total ?? 0,
      };
    },

    async resolveHandlers(storageIds) {
      const rows = await client.get<WorkflowHandlerRow[]>(
        '/workflow/designer/handler-feedback',
        { params: { storageIds } },
      );
      return rows
        .filter((row): row is WorkflowHandlerRow & { storageId: string } =>
          Boolean(row.storageId),
        )
        .map((row): WorkflowHandlerInfo => ({
          storageId: toId(row.storageId),
          handlerName: row.handlerName,
        }));
    },

    async upload(file) {
      const body = new FormData();
      body.append('file', file);
      return client.post<WorkflowFormUploadResult>(
        '/workflow/form/upload',
        body,
        {
          headers: { 'Content-Type': ContentTypeEnum.FORM_DATA },
          timeout: 60_000,
        },
      );
    },
  };

  const task: WorkflowTaskApi = {
    async completeTask(data, meta) {
      return client.post(
        '/workflow/task/completeTask',
        { ...data, taskId: toId(data.taskId) },
        createWriteConfig(meta),
      );
    },

    async executeHandle(query, body, meta) {
      return client.post('/workflow/designer/execute/handle', body, {
        params: { ...query, taskId: toId(query.taskId) },
        ...createWriteConfig(meta),
      });
    },

    async flowInfo(businessId) {
      return client.get<FlowInfoResponse>(
        `/workflow/instance/flowHisTaskList/${encodeURIComponent(businessId)}`,
      );
    },

    async getBackNodes(taskId, nodeCode) {
      const currentNodeCode = nodeCode ?? (await getTask(taskId))?.nodeCode;
      if (!currentNodeCode) {
        throw new Error('当前任务缺少节点编码，无法查询可驳回节点。');
      }
      return client.get<NextNodeInfo[]>(
        `/workflow/task/getBackTaskNode/${encodeURIComponent(toId(taskId))}/${encodeURIComponent(currentNodeCode)}`,
      );
    },

    async getInstanceByBusinessId(businessId) {
      return client.get<FlowInstanceInfo>(
        `/workflow/instance/getInfo/${encodeURIComponent(businessId)}`,
      );
    },

    async getNextNodes(data) {
      return client.post<NextNodeInfo[]>('/workflow/task/getNextNodeList', {
        taskId: toId(data.taskId),
      });
    },

    getTask,

    async loadForm(source, id) {
      const endpoint =
        source === 'history'
          ? 'hisLoad'
          : source === 'instance'
            ? 'instance'
            : 'load';
      return client.get<WorkflowExecutionForm>(
        `/workflow/designer/execute/${endpoint}/${encodeURIComponent(toId(id))}`,
      );
    },

    async markCcRead(hisTaskId) {
      return client.post(
        `/workflow/task/ccRead/${encodeURIComponent(toId(hisTaskId))}`,
      );
    },

    async pageCopies(params) {
      return client.get<WorkflowPageResult<FlowTaskInfo>>(
        '/workflow/task/pageByTaskCopy',
        { params },
      );
    },

    async pageFinished(params) {
      return client.get<WorkflowPageResult<FlowTaskInfo>>(
        '/workflow/task/pageByTaskFinish',
        { params },
      );
    },

    async pageInstances(params) {
      return client.get<WorkflowPageResult<FlowInstanceInfo>>(
        '/workflow/instance/pageByCurrent',
        { params },
      );
    },

    async pageWaiting(params) {
      return client.get<WorkflowPageResult<FlowTaskInfo>>(
        '/workflow/task/pageByTaskWait',
        { params },
      );
    },

    async rejectTask(data, meta) {
      return client.post(
        '/workflow/task/backProcess',
        { ...data, taskId: toId(data.taskId) },
        createWriteConfig(meta),
      );
    },

    async startContext(flowCode) {
      return client.get<WorkflowStartContext>(
        `/workflow/task/startContext/${encodeURIComponent(flowCode)}`,
      );
    },

    async startWorkflow(data) {
      const request = {
        ...data,
        ...(data.businessId === undefined
          ? {}
          : { businessId: toId(data.businessId) }),
        ...(data.definitionId === undefined
          ? {}
          : { definitionId: toId(data.definitionId) }),
      };
      const result = await client.post<WorkflowStartResponse>(
        '/workflow/task/startWorkFlow',
        request,
      );
      if (result.taskId === undefined || result.taskId === null) {
        throw new Error('发起流程响应缺少任务 ID。');
      }

      const response: WorkflowStartResult = {
        taskId: toId(result.taskId),
        ...(result.processInstanceId === undefined
          ? {}
          : { instanceId: toId(result.processInstanceId) }),
      };
      return response;
    },

    async transferTask(data, meta) {
      const request = { ...data, taskId: toId(data.taskId) };
      if (data.userId !== undefined) {
        request.userId = toId(data.userId);
      }
      if (data.userIds !== undefined) {
        request.userIds = data.userIds.map(toId);
      }

      return client.post(
        '/workflow/task/taskOperation/transferTask',
        request,
        createWriteConfig(meta),
      );
    },

    async claimTask(taskId, meta) {
      return client.post(
        `/workflow/task/claimTask/${encodeURIComponent(toId(taskId))}`,
        undefined,
        createWriteConfig(meta),
      );
    },
  };

  const leave: WorkflowLeaveApi = {
    async add(data) {
      return client.post<LeaveVO>('/workflow/leave', normalizeLeaveData(data));
    },

    async get(id) {
      return client.get<LeaveVO>(
        `/workflow/leave/${encodeURIComponent(toId(id))}`,
      );
    },

    async list(params) {
      return client.get<WorkflowPageResult<LeaveVO>>('/workflow/leave/list', {
        params,
      });
    },

    async remove(id) {
      return client.delete(`/workflow/leave/${encodeURIComponent(toId(id))}`);
    },

    async update(data) {
      return client.put<LeaveVO>('/workflow/leave', normalizeLeaveData(data));
    },
  };

  return {
    directory,
    form,
    start,
    task,
    ...(options.leave ? { leave } : {}),
  };
}
