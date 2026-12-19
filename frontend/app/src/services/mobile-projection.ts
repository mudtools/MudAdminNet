import type {
  MobileTaskAction,
  MobileTaskActionResult,
  MobileTaskClaim,
  MobileTaskDecision,
  MobileTaskDetail,
  MobileTaskDetailPayload,
  MobileTaskPage,
  MobileTaskSignature,
  MobileTaskSummary,
  MobileTaskTransfer,
  TaskActionType,
  TaskKind,
  WorkflowTaskRecord,
} from '@/types/mobile';
import type { PageQuery, PageResult } from '@mud/contracts';

import { $t as t } from '@/locales';
import { TaskStaleError } from '@/utils/errors';
import {
  getWorkflowTaskErrorCode,
  getWorkflowTaskErrorMessage,
  WORKFLOW_TASK_STALE,
} from '@mud/workflow/core';

export interface MobileProjectionGateway {
  claim(input: MobileTaskClaim): Promise<unknown>;
  complete(input: MobileTaskDecision): Promise<unknown>;
  detail(taskId: string): Promise<MobileTaskDetailPayload>;
  list(
    kind: TaskKind,
    query: PageQuery,
  ): Promise<PageResult<WorkflowTaskRecord>>;
  signature(input: MobileTaskSignature): Promise<unknown>;
  transfer(input: MobileTaskTransfer): Promise<unknown>;
}

export interface MobileProjectionResolver {
  claim(input: MobileTaskClaim): Promise<MobileTaskActionResult>;
  complete(input: MobileTaskDecision): Promise<MobileTaskActionResult>;
  detail(taskId: string): Promise<MobileTaskDetail>;
  list(kind: TaskKind, query: PageQuery): Promise<MobileTaskPage>;
  signature(input: MobileTaskSignature): Promise<MobileTaskActionResult>;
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
    t('pages.app.tasks.projection.unnamedFlow')
  );
}

export function projectTaskSummary(
  record: MobileTaskDetailPayload | WorkflowTaskRecord,
): MobileTaskSummary {
  return {
    businessId: record.businessId,
    createByName: record.createByName,
    createTime: record.createTime,
    flowName: record.flowName || t('pages.app.tasks.projection.defaultFlow'),
    id: taskId(record),
    instanceId: String(record.instanceId ?? record.id),
    nodeName: record.nodeName || t('pages.app.tasks.projection.defaultFlow'),
    title: titleOf(record),
    unread: record.ccUnread === true,
  };
}

const ACTION_LABEL_KEYS: Record<TaskActionType, string> = {
  addSignature: 'pages.app.tasks.actions.addSignature',
  approve: 'pages.app.tasks.actions.approve',
  claim: 'pages.app.tasks.actions.claim',
  reductionSignature: 'pages.app.tasks.actions.reductionSignature',
  reject: 'pages.app.tasks.actions.reject',
  transfer: 'pages.app.tasks.actions.transfer',
};

function actionType(action: MobileTaskAction): TaskActionType | undefined {
  const type = action.type as string;
  if (Object.hasOwn(ACTION_LABEL_KEYS, type)) {
    return type as TaskActionType;
  }
  const code = action.code.toUpperCase();
  if (['AGREE', 'APPROVE', 'PASS'].includes(code)) return 'approve';
  if (['BACK', 'REJECT', 'REJECTION'].includes(code)) return 'reject';
  if (['DELEGATE', 'TRANSFER'].includes(code)) return 'transfer';
  if (code === 'CLAIM') return 'claim';
  if (code === 'ADDSIGNATURE') return 'addSignature';
  if (code === 'REDUCTIONSIGNATURE') return 'reductionSignature';
  return undefined;
}

/** ButtonList 只用于展示，授权动作只取服务端移动投影的显式 actions。 */
export function projectActions(payload: MobileTaskDetailPayload) {
  const source = payload.availableActions ?? payload.actions ?? [];
  const seen = new Set<string>();
  const actions: MobileTaskAction[] = [];
  for (const action of source) {
    const type = actionType(action);
    if (!type || seen.has(type) || action.enabled === false) continue;
    seen.add(type);
    actions.push({
      ...action,
      code: action.code || type,
      label: action.label || t(ACTION_LABEL_KEYS[type]),
      type,
    });
  }
  return actions;
}

function versionOf(payload: MobileTaskDetailPayload) {
  const version = Number(payload.version);
  if (!Number.isSafeInteger(version) || version < 0) {
    throw new Error(t('pages.app.tasks.projection.invalidVersion'));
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
    formCustom: payload.formCustom,
    formPath: payload.formPath,
    formSections,
    hisTaskId: payload.hisTaskId ? String(payload.hisTaskId) : undefined,
    invalidReason: payload.invalidReason,
    readOnly: payload.readOnly ?? true,
    timeline: payload.timeline ?? [],
    version: versionOf(payload),
  };
}

function validateVersion(version: number) {
  if (!Number.isSafeInteger(version) || version < 0) {
    throw new Error(t('pages.app.tasks.projection.taskVersionInvalid'));
  }
}

function validateIdempotencyKey(key: string) {
  if (!key.trim()) {
    throw new Error(t('pages.app.tasks.projection.missingIdempotencyKey'));
  }
}

async function resolveWrite(
  write: () => Promise<unknown>,
): Promise<MobileTaskActionResult> {
  try {
    await write();
    return {
      message: t('pages.app.tasks.projection.success'),
      replayed: false,
    };
  } catch (error) {
    const code = getWorkflowTaskErrorCode(error);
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
    async claim(input) {
      validateVersion(input.expectedVersion);
      validateIdempotencyKey(input.idempotencyKey);
      return resolveWrite(() => gateway.claim(input));
    },
    async complete(input) {
      validateVersion(input.expectedVersion);
      validateIdempotencyKey(input.idempotencyKey);
      return resolveWrite(() => gateway.complete(input));
    },
    async detail(taskId) {
      if (!taskId.trim()) {
        throw new Error(t('pages.app.tasks.projection.taskIdRequired'));
      }
      return projectTaskDetail(await gateway.detail(taskId));
    },
    async list(kind, query) {
      const page = await gateway.list(kind, query);
      return {
        items: page.rows.map(projectTaskSummary),
        pageNum: query.pageNum ?? 1,
        pageSize: query.pageSize ?? page.rows.length,
        total: page.total,
      };
    },
    async signature(input) {
      validateVersion(input.expectedVersion);
      validateIdempotencyKey(input.idempotencyKey);
      if (!input.targetUserIds.length) {
        throw new Error(t('pages.app.tasks.projection.selectTargetUsers'));
      }
      return resolveWrite(() => gateway.signature(input));
    },
    async transfer(input) {
      validateVersion(input.expectedVersion);
      validateIdempotencyKey(input.idempotencyKey);
      if (!input.targetUserId.trim()) {
        throw new Error(t('pages.app.tasks.projection.selectTransferUser'));
      }
      return resolveWrite(() => gateway.transfer(input));
    },
  };
}
