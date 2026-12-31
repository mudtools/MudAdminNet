import type { ID } from '@mud/contracts';

import type {
  LeaveFormData,
  LeaveFormValues,
  LeaveVO,
  StartWorkFlowReqData,
  WorkflowStartResult,
} from '../../core/index.js';
import type {
  WorkflowApiResolver,
  WorkflowLeaveApi,
  WorkflowViewContext,
} from '../api.js';

import { ref } from 'vue';

import {
  buildLeaveStartRequest,
  calculateLeaveDays,
  createStartAttemptId,
  createStartIdempotencyKey,
  LEAVE_FLOW_CODE,
} from '../../core/index.js';
import { recordWorkflowStartUsage } from '../../core/start-history.js';
import { useWorkflowContext } from '../context.js';
import { useAsyncGuard } from './async-guard.js';

export interface WorkflowLeaveSubmitResult {
  leave: LeaveVO;
  workflow?: WorkflowStartResult;
}

export interface UseWorkflowLeaveOptions {
  api?: WorkflowApiResolver;
  context?: WorkflowViewContext;
  definitionId?: () => string | undefined;
  initialValue?: LeaveVO;
  leaveId?: ID;
}

export function useWorkflowLeave(options: UseWorkflowLeaveOptions = {}) {
  const context = options.context ?? useWorkflowContext();
  const resolveApi = () => options.api ?? context.api;
  const loading = ref(false);
  const submitting = ref(false);
  const error = ref('');
  const leave = ref<LeaveVO | null>(options.initialValue ?? null);
  const guard = useAsyncGuard();
  let leaveId: ID | undefined = options.leaveId;
  let startIntent: null | { attemptId: string; signature: string } = null;

  function leaveApi(): WorkflowLeaveApi {
    const api = resolveApi();
    if (!api.leave) {
      throw new Error('组合根未注入工作流请假 API resolver');
    }
    return api.leave;
  }

  async function load(
    id: ID = leaveId ?? leave.value?.id ?? '',
  ): Promise<void> {
    if (id === '') return;
    leaveId = id;
    const token = guard.next();
    loading.value = true;
    error.value = '';
    try {
      const result = await leaveApi().get(id);
      if (guard.isCurrent(token)) leave.value = result;
    } catch (cause) {
      if (guard.isCurrent(token)) {
        error.value = toErrorMessage(cause, '请假详情加载失败');
      }
    } finally {
      if (guard.isCurrent(token)) loading.value = false;
    }
  }

  async function save(values: LeaveFormValues): Promise<LeaveVO> {
    const days = calculateLeaveDays(values.startDate, values.endDate);
    if (!days) {
      throw new Error('请选择有效的请假日期范围');
    }
    const data: LeaveFormData = {
      ...values,
      leaveDays: days,
    };
    const id = leave.value?.id ?? leaveId;
    const result =
      id !== undefined && id !== ''
        ? await leaveApi().update({ ...data, id })
        : await leaveApi().add(data);
    leave.value = result;
    return result;
  }

  function beginSubmit(): void {
    if (submitting.value) {
      throw new Error('操作尚未完成，请稍后重试');
    }
    submitting.value = true;
    error.value = '';
  }

  async function saveDraft(values: LeaveFormValues): Promise<LeaveVO> {
    beginSubmit();
    try {
      return await save(values);
    } catch (cause) {
      error.value = toErrorMessage(cause, '请假草稿保存失败');
      throw cause;
    } finally {
      submitting.value = false;
    }
  }

  async function submitAndStart(
    values: LeaveFormValues,
  ): Promise<WorkflowLeaveSubmitResult> {
    beginSubmit();
    try {
      const definitionId = options.definitionId?.();
      const saved = await save(values);
      const api = resolveApi();
      const startContext = await api.task.startContext(LEAVE_FLOW_CODE);
      const request = buildLeaveStartRequest(saved, startContext);
      const signature = startIntentSignature(request);
      if (!startIntent || startIntent.signature !== signature) {
        startIntent = { attemptId: createStartAttemptId(), signature };
      }
      const scopeId =
        String(request.definitionId ?? '').trim() ||
        request.flowCode ||
        LEAVE_FLOW_CODE;
      const workflow = await api.task.startWorkflow(request, {
        idempotencyKey: createStartIdempotencyKey(
          scopeId,
          startIntent.attemptId,
        ),
      });
      startIntent = null;
      if (definitionId) {
        recordWorkflowStartUsage(
          context.namespace?.trim() || 'workflow',
          definitionId,
        );
      }
      return { leave: saved, workflow };
    } catch (cause) {
      error.value = toErrorMessage(cause, '请假申请发起失败');
      throw cause;
    } finally {
      submitting.value = false;
    }
  }

  function reset(): void {
    leave.value = null;
    leaveId = undefined;
    error.value = '';
    guard.next();
    loading.value = false;
    submitting.value = false;
    startIntent = null;
  }

  return {
    error,
    leave,
    load,
    loading,
    reset,
    saveDraft,
    submitAndStart,
    submitting,
  };
}

function toErrorMessage(error: unknown, fallback: string): string {
  return error instanceof Error && error.message ? error.message : fallback;
}

/** 发起意图签名：流程编码、定义、修订号、标题、业务单与变量任一变化都视为新意图。 */
function startIntentSignature(request: StartWorkFlowReqData): string {
  return JSON.stringify([
    request.flowCode ?? LEAVE_FLOW_CODE,
    request.definitionId ?? '',
    request.expectedRevision ?? '',
    request.businessId ?? '',
    request.businessTitle ?? '',
    request.variables ?? null,
  ]);
}
