import type { DictData } from '@mud/contracts';
import type { DefJson, FlowFormVo } from '@mud/contracts/workflow';
import type {
  FlowInfoResponse,
  FlowInstanceInfo,
  FlowTaskInfo,
  LeaveFormData,
  LeaveVO,
  NextNodeInfo,
  StartableDefinition,
  WorkflowDictOption,
  WorkflowExecutionForm,
  WorkflowFormUploadResult,
  WorkflowHandlerInfo,
  WorkflowPageResult,
  WorkflowRemoteOptionItem,
  WorkflowRemoteOptionSource,
  WorkflowStartContext,
  WorkflowStartResult,
  WorkflowWriteMeta,
} from '@mud/workflow/core';
import type {
  WorkflowApiResolver,
  WorkflowDirectoryApi,
  WorkflowFormRuntimeApi,
  WorkflowLeaveApi,
  WorkflowStartApi,
  WorkflowTaskApi,
} from '@mud/workflow/views';

import { runtime } from '@/runtime';
import { ContentTypeEnum } from '@mud/contracts/http';

interface WorkflowUser {
  deptId?: null | number | string;
  nickName?: null | string;
  userId: number | string;
  userName: string;
}

interface WorkflowUserPage {
  rows: WorkflowUser[];
  total: number;
}

interface WorkflowStartResponse {
  processInstanceId?: string;
  taskId?: null | string;
}

interface WorkflowHandlerRow {
  storageId?: string;
  handlerCode?: string;
  handlerName?: null | string;
}

interface WorkflowHandlerPage {
  handlerAuths?: { rows?: WorkflowHandlerRow[] };
}

const dictOptionCache = new Map<string, Promise<WorkflowDictOption[]>>();

function toId(id: number | string): string {
  return String(id);
}

function createWriteConfig(meta?: WorkflowWriteMeta) {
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

async function getTask(taskId: number | string): Promise<FlowTaskInfo | null> {
  return runtime.http.get<FlowTaskInfo>(
    `/workflow/task/getTask/${encodeURIComponent(toId(taskId))}`,
  );
}

const directory: WorkflowDirectoryApi = {
  async uploadFiles(files) {
    return Promise.all(
      files.map(async (file) => {
        const body = new FormData();
        body.append('file', file);
        const result = await runtime.http.post<{ ossId?: null | string }>(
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
    const page = await runtime.http.get<WorkflowUserPage>(
      '/workflow/designer/user-options',
      { params },
    );

    return {
      rows: page.rows.map((user) => {
        const userId = user.userId;
        if (userId === undefined || userId === null) {
          throw new Error('用户列表响应缺少用户 ID。');
        }
        return {
          userId: toId(userId),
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
    const rows = await runtime.http.get<StartableDefinition[]>(
      '/workflow/form/startable',
    );
    return rows.map((row) => ({
      ...row,
      definitionId: toId(row.definitionId),
      formId: row.formId == null ? row.formId : toId(row.formId),
    }));
  },

  async loadOnlineForm(definitionId) {
    const onlineForm = await runtime.http.get<FlowFormVo>(
      `/workflow/form/startable/${encodeURIComponent(definitionId)}`,
    );
    return { form: onlineForm };
  },

  async startOnline(data) {
    const result = await runtime.http.post<WorkflowStartResponse>(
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
    return runtime.http.get<DefJson>(
      `/workflow/form/startable/${encodeURIComponent(definitionId)}/preview`,
    );
  },
};

const form: WorkflowFormRuntimeApi = {
  async listDictOptions(dictType) {
    let request = dictOptionCache.get(dictType);
    if (!request) {
      request = runtime.http
        .get<DictData[]>(
          `/system/dict/data/type/${encodeURIComponent(dictType)}`,
        )
        .then((rows) =>
          rows.map((row) => ({
            label: row.dictLabel,
            value: row.dictValue,
          })),
        );
      dictOptionCache.set(dictType, request);
      void request.catch(() => dictOptionCache.delete(dictType));
    }
    return request;
  },

  async listOptionSources() {
    return runtime.http.get<WorkflowRemoteOptionSource[]>(
      '/workflow/form/options',
    );
  },

  async listOptions(sourceKey) {
    return runtime.http.get<WorkflowRemoteOptionItem[]>(
      `/workflow/form/options/${encodeURIComponent(sourceKey)}`,
    );
  },

  async searchHandlers(query) {
    const result = await runtime.http.get<WorkflowHandlerPage>(
      '/workflow/designer/handler-result',
      { params: query },
    );
    return (result.handlerAuths?.rows ?? [])
      .filter((row): row is WorkflowHandlerRow & { storageId: string } =>
        Boolean(row.storageId),
      )
      .map((row) => ({
        storageId: toId(row.storageId),
        handlerCode: row.handlerCode,
        handlerName: row.handlerName,
      }));
  },

  async resolveHandlers(storageIds) {
    const rows = await runtime.http.get<WorkflowHandlerRow[]>(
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
    return runtime.http.post<WorkflowFormUploadResult>(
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
    return runtime.http.post(
      '/workflow/task/completeTask',
      { ...data, taskId: toId(data.taskId) },
      createWriteConfig(meta),
    );
  },

  async executeHandle(query, body, meta) {
    return runtime.http.post('/workflow/designer/execute/handle', body, {
      params: { ...query, taskId: toId(query.taskId) },
      ...createWriteConfig(meta),
    });
  },

  async flowInfo(businessId) {
    return runtime.http.get<FlowInfoResponse>(
      `/workflow/instance/flowHisTaskList/${encodeURIComponent(businessId)}`,
    );
  },

  async getBackNodes(taskId, nodeCode) {
    const currentNodeCode = nodeCode ?? (await getTask(taskId))?.nodeCode;
    if (!currentNodeCode) {
      throw new Error('当前任务缺少节点编码，无法查询可驳回节点。');
    }

    return runtime.http.get<NextNodeInfo[]>(
      `/workflow/task/getBackTaskNode/${encodeURIComponent(toId(taskId))}/${encodeURIComponent(currentNodeCode)}`,
    );
  },

  async getInstanceByBusinessId(businessId) {
    return runtime.http.get<FlowInstanceInfo>(
      `/workflow/instance/getInfo/${encodeURIComponent(businessId)}`,
    );
  },

  async getNextNodes(data) {
    return runtime.http.post<NextNodeInfo[]>('/workflow/task/getNextNodeList', {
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
    return runtime.http.get<WorkflowExecutionForm>(
      `/workflow/designer/execute/${endpoint}/${encodeURIComponent(toId(id))}`,
    );
  },

  async markCcRead(hisTaskId) {
    return runtime.http.post(
      `/workflow/task/ccRead/${encodeURIComponent(toId(hisTaskId))}`,
    );
  },

  async pageCopies(params) {
    return runtime.http.get<WorkflowPageResult<FlowTaskInfo>>(
      '/workflow/task/pageByTaskCopy',
      { params },
    );
  },

  async pageFinished(params) {
    return runtime.http.get<WorkflowPageResult<FlowTaskInfo>>(
      '/workflow/task/pageByTaskFinish',
      { params },
    );
  },

  async pageInstances(params) {
    return runtime.http.get<WorkflowPageResult<FlowInstanceInfo>>(
      '/workflow/instance/pageByCurrent',
      { params },
    );
  },

  async pageWaiting(params) {
    return runtime.http.get<WorkflowPageResult<FlowTaskInfo>>(
      '/workflow/task/pageByTaskWait',
      { params },
    );
  },

  async rejectTask(data, meta) {
    return runtime.http.post(
      '/workflow/task/backProcess',
      { ...data, taskId: toId(data.taskId) },
      createWriteConfig(meta),
    );
  },

  async startContext(flowCode) {
    return runtime.http.get<WorkflowStartContext>(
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
    const result = await runtime.http.post<WorkflowStartResponse>(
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

    return runtime.http.post(
      '/workflow/task/taskOperation/transferTask',
      request,
      createWriteConfig(meta),
    );
  },

  async claimTask(taskId, meta) {
    return runtime.http.post(
      `/workflow/task/claimTask/${encodeURIComponent(toId(taskId))}`,
      undefined,
      createWriteConfig(meta),
    );
  },
};

const leave: WorkflowLeaveApi = {
  async add(data) {
    return runtime.http.post<LeaveVO>(
      '/workflow/leave',
      normalizeLeaveData(data),
    );
  },

  async get(id) {
    return runtime.http.get<LeaveVO>(
      `/workflow/leave/${encodeURIComponent(toId(id))}`,
    );
  },

  async list(params) {
    return runtime.http.get<WorkflowPageResult<LeaveVO>>(
      '/workflow/leave/list',
      { params },
    );
  },

  async remove(id) {
    return runtime.http.delete(
      `/workflow/leave/${encodeURIComponent(toId(id))}`,
    );
  },

  async update(data) {
    return runtime.http.put<LeaveVO>(
      '/workflow/leave',
      normalizeLeaveData(data),
    );
  },
};

export const workflowApiResolver: WorkflowApiResolver = {
  directory,
  form,
  leave,
  start,
  task,
};
