import type {
  MobileTaskAction,
  MobileTaskActionResult,
  MobileTaskDecision,
  MobileTaskDetail,
  MobileTaskDetailPayload,
  MobileTaskPage,
  MobileTaskSummary,
  MobileTaskTransfer,
  MudId,
  PageQuery,
  PageResult,
  TaskActionType,
  TaskKind,
  WorkflowTaskRecord,
} from '@/types/mobile';

import { TaskStaleError } from '@/utils/errors';
import {
  getWorkflowTaskErrorCode,
  getWorkflowTaskErrorMessage,
  WORKFLOW_TASK_ALREADY_PROCESSED,
  WORKFLOW_TASK_STALE,
} from '@mud/workflow/core';

export interface MobileProjectionGateway {
  complete(input: MobileTaskDecision): Promise<unknown>;
  detail(taskId: string): Promise<MobileTaskDetailPayload>;
  list(
    kind: TaskKind,
    query: PageQuery,
  ): Promise<PageResult<WorkflowTaskRecord>>;
  transfer(input: MobileTaskTransfer): Promise<unknown>;
}

export interface MobileProjectionResolver {
  complete(input: MobileTaskDecision): Promise<MobileTaskActionResult>;
  detail(taskId: string): Promise<MobileTaskDetail>;
  list(kind: TaskKind, query: PageQuery): Promise<MobileTaskPage>;
  transfer(input: MobileTaskTransfer): Promise<MobileTaskActionResult>;
}

function taskId(record: Omit<WorkflowTaskRecord, 'version'>) {
  return String(record.taskId ?? record.id);
}

function titleOf(record: Omit<WorkflowTaskRecord, 'version'>) {
  return (
    record.businessTitle ||
    record.flowName ||
    record.businessCode ||
    '未命名流程'
  );
}

export function projectTaskSummary(
  record: MobileTaskDetailPayload | WorkflowTaskRecord,
): MobileTaskSummary {
  return {
    businessId: record.businessId,
    createByName: record.createByName,
    createTime: record.createTime,
    flowName: record.flowName || '流程审批',
    id: taskId(record),
    instanceId: String(record.instanceId ?? record.id),
    nodeName: record.nodeName || '流程审批',
    title: titleOf(record),
    unread: record.ccUnread === true,
  };
}

function actionType(action: MobileTaskAction): TaskActionType | undefined {
  if (
    action.type === 'approve' ||
    action.type === 'reject' ||
    action.type === 'transfer'
  ) {
    return action.type;
  }
  const code = action.code.toUpperCase();
  if (['AGREE', 'APPROVE', 'PASS'].includes(code)) return 'approve';
  if (['BACK', 'REJECT', 'REJECTION'].includes(code)) return 'reject';
  if (['DELEGATE', 'TRANSFER'].includes(code)) return 'transfer';
  return undefined;
}

/** ButtonList 只用于展示，授权动作只取服务端移动投影的显式 actions。 */
export function projectActions(payload: MobileTaskDetailPayload) {
  const source = payload.availableActions ?? payload.actions ?? [];
  const seen = new Set<string>();
  const actions: MobileTaskAction[] = [];
  for (const action of source) {
    const type = actionType(action);
    if (!type || seen.has(type)) continue;
    seen.add(type);
    actions.push({
      ...action,
      code: action.code || type,
      label:
        action.label ||
        { approve: '同意', reject: '驳回', transfer: '转办' }[type],
      type,
    });
  }
  return actions;
}

function versionOf(payload: MobileTaskDetailPayload) {
  const version = Number(payload.version);
  if (!Number.isSafeInteger(version) || version < 0) {
    throw new Error('移动办理投影缺少有效版本号，已禁止提交。');
  }
  return version;
}

export function projectTaskDetail(
  payload: MobileTaskDetailPayload,
): MobileTaskDetail {
  const formSections = payload.formSections?.length
    ? payload.formSections
    : [
        {
          fields: Object.entries(payload.formValues ?? {}).map(
            ([label, value]) => ({
              label,
              value,
            }),
          ),
        },
      ];

  return {
    ...projectTaskSummary(payload),
    actions: projectActions(payload),
    attachments: (payload.attachments ?? []).filter(
      (item) => item.id && item.name && item.url,
    ),
    fieldPermissions: payload.fieldPermissions ?? {},
    formCustom: payload.formCustom,
    formPath: payload.formPath,
    formSections,
    invalidReason: payload.invalidReason,
    readOnly: payload.readOnly ?? true,
    timeline: payload.timeline ?? [],
    version: versionOf(payload),
  };
}

function validateVersion(version: number) {
  if (!Number.isSafeInteger(version) || version < 0) {
    throw new Error('任务版本无效，请刷新详情。');
  }
}

function validateIdempotencyKey(key: string) {
  if (!key.trim()) {
    throw new Error('缺少幂等键，已阻止重复提交。');
  }
}

async function resolveWrite(
  write: () => Promise<unknown>,
): Promise<MobileTaskActionResult> {
  try {
    await write();
    return { message: '办理成功', replayed: false };
  } catch (error) {
    const code = getWorkflowTaskErrorCode(error);
    if (code === WORKFLOW_TASK_ALREADY_PROCESSED) {
      return { message: '任务已办理，已展示首次办理结果', replayed: true };
    }
    if (code === WORKFLOW_TASK_STALE) {
      throw new TaskStaleError(getWorkflowTaskErrorMessage(error));
    }
    throw error;
  }
}

export function createMobileProjectionResolver(
  gateway: MobileProjectionGateway,
): MobileProjectionResolver {
  return {
    async complete(input) {
      validateVersion(input.expectedVersion);
      validateIdempotencyKey(input.idempotencyKey);
      return resolveWrite(() => gateway.complete(input));
    },
    async detail(taskId) {
      if (!taskId.trim()) throw new Error('任务标识不能为空。');
      return projectTaskDetail(await gateway.detail(taskId));
    },
    async list(kind, query) {
      const page = await gateway.list(kind, query);
      return {
        items: page.rows.map(projectTaskSummary),
        pageNum: query.pageNum,
        pageSize: query.pageSize,
        total: page.total,
      };
    },
    async transfer(input) {
      validateVersion(input.expectedVersion);
      validateIdempotencyKey(input.idempotencyKey);
      if (!input.targetUserId.trim()) throw new Error('请选择转办人。');
      return resolveWrite(() => gateway.transfer(input));
    },
  };
}

export function asMobileId(value: MudId) {
  return String(value);
}
