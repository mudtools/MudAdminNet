import type { ID } from '@mud/contracts';

import type {
  BackProcessReqData,
  CompleteTaskReqData,
  ExecuteHandleBody,
  ExecuteHandleQuery,
  FlowTaskInfo,
  TaskOperationData,
  WorkflowTaskAction,
  WorkflowTaskActionResult,
  WorkflowWriteMeta,
} from '../../core/index.js';
import type { WorkflowApiResolver, WorkflowViewContext } from '../api.js';

import { computed, ref } from 'vue';

import {
  createTaskAttemptId,
  createTaskIdempotencyKey,
} from '../../core/idempotency.js';
import {
  getTaskActionAvailability,
  getWorkflowTaskErrorCode,
  getWorkflowTaskErrorMessage,
  WorkflowTaskActionError,
} from '../../core/task-actions.js';
import { useWorkflowContext } from '../context.js';

export interface WorkflowTaskActionInput {
  assigneeMap?: Record<string, string>;
  fileId?: string;
  flowCopyList?: { userId: string; userName: string }[];
  formData?: Record<string, unknown>;
  message?: string;
  messageType?: string[];
  nodeCode?: string;
  notice?: string;
  userId?: ID;
  variables?: Record<string, unknown>;
}

export interface UseWorkflowTaskActionsOptions {
  api?: WorkflowApiResolver;
  context?: WorkflowViewContext;
  createAttemptId?: () => string;
  hasEditAccess?: (codes: string[]) => boolean;
}

export function useWorkflowTaskActions(
  options: UseWorkflowTaskActionsOptions = {},
) {
  const context = options.context ?? useWorkflowContext();
  const resolveApi = () => options.api ?? context.api;
  const submitting = ref(false);
  const error = ref<Error | null>(null);
  const lastResult = ref<null | WorkflowTaskActionResult>(null);
  const keys = new Map<string, string>();
  let pending: null | {
    action: WorkflowTaskAction;
    promise: Promise<void>;
    taskId: string;
  } = null;

  const errorCode = computed(() => getWorkflowTaskErrorCode(error.value));
  const errorMessage = computed(() =>
    error.value ? getWorkflowTaskErrorMessage(error.value) : '',
  );

  async function execute(
    action: WorkflowTaskAction,
    task: FlowTaskInfo,
    input: WorkflowTaskActionInput = {},
  ): Promise<void> {
    if (pending) {
      if (pending.taskId === task.id && pending.action === action) {
        return pending.promise;
      }
      throw new WorkflowTaskActionError('TASK_BUSY', '当前操作尚未完成');
    }
    const availability = getTaskActionAvailability(
      task,
      (options.hasEditAccess ?? ((codes) => context.hasAccess(codes)))([
        'workflow:task:edit',
      ]),
    ).find((item) => item.action === action);
    if (!availability?.enabled) {
      const cause = new WorkflowTaskActionError(
        'TASK_ACTION_UNAVAILABLE',
        availability?.reason ?? '当前任务不可办理',
      );
      error.value = cause;
      throw cause;
    }
    if (action === 'transfer' && !input.userId) {
      const cause = new WorkflowTaskActionError(
        'TASK_TRANSFER_USER_REQUIRED',
        '请选择转办人员',
      );
      error.value = cause;
      throw cause;
    }

    error.value = null;
    const promise = submit(action, task, input);
    pending = { action, promise, taskId: task.id };
    submitting.value = true;
    try {
      await promise;
    } finally {
      if (pending?.promise === promise) {
        pending = null;
        submitting.value = false;
      }
    }
  }

  async function submit(
    action: WorkflowTaskAction,
    task: FlowTaskInfo,
    input: WorkflowTaskActionInput,
  ): Promise<void> {
    const cacheKey = `${task.id}:${action}`;
    const idempotencyKey =
      keys.get(cacheKey) ??
      createTaskIdempotencyKey(
        task.id,
        action,
        (options.createAttemptId ?? createTaskAttemptId)(),
      );
    keys.set(cacheKey, idempotencyKey);
    const meta: WorkflowWriteMeta = {
      idempotencyKey,
      ...(typeof task.taskVersion === 'number'
        ? { expectedVersion: task.taskVersion }
        : {}),
    };

    try {
      const api = resolveApi();
      if (action === 'approve' || action === 'reject') {
        await submitApproval(action, task, input, meta);
      } else if (action === 'transfer') {
        const data: TaskOperationData = {
          message: input.message,
          taskId: task.id,
          userId: input.userId,
        };
        await api.task.transferTask(data, meta);
      } else {
        await api.task.claimTask(task.id, meta);
      }
      keys.delete(cacheKey);
      lastResult.value = { action, taskId: task.id };
    } catch (cause) {
      // 网络失败或超时时保留原键，显式重试仍指向同一次操作意图。
      const code = getWorkflowTaskErrorCode(cause);
      error.value = code
        ? new WorkflowTaskActionError(code, getWorkflowTaskErrorMessage(cause))
        : cause instanceof Error
          ? cause
          : new Error(getWorkflowTaskErrorMessage(cause));
      throw error.value;
    }
  }

  async function submitApproval(
    action: 'approve' | 'reject',
    task: FlowTaskInfo,
    input: WorkflowTaskActionInput,
    meta: WorkflowWriteMeta,
  ): Promise<void> {
    const api = resolveApi();
    if (task.formCustom === 'Y') {
      const query: ExecuteHandleQuery = {
        message: input.message,
        nodeCode: input.nodeCode,
        skipType: action === 'approve' ? 'PASS' : 'REJECT',
        taskId: task.id,
      };
      const body: ExecuteHandleBody = {
        assigneeMap: input.assigneeMap,
        fileId: input.fileId,
        flowCopyList: input.flowCopyList,
        formData: input.formData,
        messageType: input.messageType ?? ['1'],
        notice: input.notice,
      };
      await api.task.executeHandle(query, body, meta);
      return;
    }
    if (action === 'reject') {
      const data: BackProcessReqData = {
        fileId: input.fileId,
        message: input.message,
        nodeCode: input.nodeCode,
        taskId: task.id,
      };
      await api.task.rejectTask(data, meta);
      return;
    }
    const data: CompleteTaskReqData = {
      assigneeMap: input.assigneeMap,
      fileId: input.fileId,
      flowCopyList: input.flowCopyList,
      message: input.message,
      messageType: input.messageType ?? ['1'],
      notice: input.notice,
      skipType: 'PASS',
      taskId: task.id,
      variables: input.variables,
    };
    await api.task.completeTask(data, meta);
  }

  function resetError(): void {
    error.value = null;
  }

  return {
    error,
    errorCode,
    errorMessage,
    execute,
    lastResult,
    resetError,
    submitting,
  };
}
