import type { FlowTaskInfo } from './runtime-types.js';

export type WorkflowTaskAction = 'approve' | 'claim' | 'reject' | 'transfer';

export const WORKFLOW_TASK_ALREADY_PROCESSED = 'TASK_ALREADY_PROCESSED';
export const WORKFLOW_TASK_STALE = 'TASK_STALE';
/** 设计修订号冲突：仍是 601，但需与普通并发冲突/权限收回区分。 */
export const WORKFLOW_REVISION_CONFLICT = 'WORKFLOW_REVISION_CONFLICT';

export class WorkflowTaskActionError extends Error {
  constructor(
    public readonly code: string,
    message: string,
  ) {
    super(message);
    this.name = 'WorkflowTaskActionError';
  }
}

export interface WorkflowActionAvailability {
  action: WorkflowTaskAction;
  enabled: boolean;
  label: string;
  reason?: string;
}

const ACTION_LABELS: Record<WorkflowTaskAction, string> = {
  approve: '同意',
  claim: '认领',
  reject: '驳回',
  transfer: '转办',
};

const RUNNING_STATUSES = new Set(['back', 'draft', 'waiting']);
const DEFAULT_BUTTONS = ['back', 'copy', 'file', 'termination'];

export function isRunningWorkflowStatus(status?: null | string): boolean {
  return Boolean(status && RUNNING_STATUSES.has(status));
}

export function hasNodeButton(
  task: Pick<FlowTaskInfo, 'buttonList'>,
  button: string,
): boolean {
  return (task.buttonList ?? DEFAULT_BUTTONS).includes(button);
}

/**
 * 节点 buttonList 仅决定按钮是否展示，不能代替服务端权限。
 * 调用方仍必须注入 workflow:task:edit 的访问判断。
 */
export function getTaskActionAvailability(
  task: FlowTaskInfo | null | undefined,
  hasEditAccess = false,
): WorkflowActionAvailability[] {
  const buttonSet = new Set(task?.buttonList ?? DEFAULT_BUTTONS);

  function result(action: WorkflowTaskAction): WorkflowActionAvailability {
    if (!task) {
      return {
        action,
        enabled: false,
        label: ACTION_LABELS[action],
        reason: '任务详情尚未加载',
      };
    }
    if (task.invalidReason) {
      return {
        action,
        enabled: false,
        label: ACTION_LABELS[action],
        reason: task.invalidReason,
      };
    }
    if (!isRunningWorkflowStatus(task.flowStatus)) {
      return {
        action,
        enabled: false,
        label: ACTION_LABELS[action],
        reason: '流程已结束或失效',
      };
    }
    if (!hasEditAccess) {
      return {
        action,
        enabled: false,
        label: ACTION_LABELS[action],
        reason: '无任务办理权限',
      };
    }
    if (action === 'approve') {
      return { action, enabled: true, label: ACTION_LABELS[action] };
    }
    if (action === 'claim') {
      return {
        action,
        enabled: task.claimable,
        label: ACTION_LABELS[action],
        ...(task.claimable ? {} : { reason: '当前任务不可认领' }),
      };
    }
    const button = action === 'reject' ? 'back' : 'transfer';
    if (!buttonSet.has(button)) {
      return {
        action,
        enabled: false,
        label: ACTION_LABELS[action],
        reason: `当前节点未配置${ACTION_LABELS[action]}按钮`,
      };
    }
    return { action, enabled: true, label: ACTION_LABELS[action] };
  }

  return [
    result('approve'),
    result('reject'),
    result('transfer'),
    result('claim'),
  ];
}

export function getEnabledTaskActions(
  task: FlowTaskInfo | null | undefined,
  hasEditAccess = false,
): WorkflowActionAvailability[] {
  return getTaskActionAvailability(task, hasEditAccess).filter(
    (item) => item.enabled,
  );
}

export function getWorkflowTaskErrorCode(error: unknown): string | undefined {
  if (typeof error === 'string') {
    return isTaskErrorCode(error) ? error : undefined;
  }
  if (!error || typeof error !== 'object') return undefined;
  const record = error as Record<string, unknown>;
  for (const key of ['code', 'errorCode', 'businessCode']) {
    const value = record[key];
    if (typeof value === 'string' && isTaskErrorCode(value)) return value;
  }
  return undefined;
}

export function getWorkflowTaskErrorMessage(
  error: unknown,
  fallback = '任务办理失败，请稍后重试',
): string {
  const code = getWorkflowTaskErrorCode(error);
  if (code === WORKFLOW_TASK_ALREADY_PROCESSED) {
    return '任务已处理，请刷新后查看最新状态';
  }
  if (code === WORKFLOW_TASK_STALE) {
    return '任务状态已变化，请刷新后重新办理';
  }
  if (error instanceof Error && error.message) return error.message;
  return fallback;
}

function isTaskErrorCode(value: string): boolean {
  return (
    value === WORKFLOW_TASK_ALREADY_PROCESSED ||
    value === WORKFLOW_TASK_STALE ||
    value === WORKFLOW_REVISION_CONFLICT
  );
}
