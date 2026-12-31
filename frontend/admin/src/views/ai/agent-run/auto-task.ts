import type {
  AiAutoTask,
  AiAutoTaskBo,
  AiAutoTaskOptions,
  AiAutoTaskSchedule,
  AiAutoTaskScheduleKind,
} from '@mud/contracts/ai';

import { isValidQuartzCron } from '@mud/foundation/utils';

import errorKeywords from './auto-task-error-keywords.json';

/** 自动任务 i18n 命名空间（与 pages/ai/agentRun.json 的 autoTask 节点对齐） */
export const AUTO_TASK_MESSAGE_NS = 'pages.ai.agentRun.autoTask';

/** 列表默认分页大小 */
export const AUTO_TASK_PAGE_SIZE = 10;

/** Cron 表达式最大长度（与后端 CustomJobConstants.MaxCronExpressionLength 对齐） */
export const AUTO_TASK_CRON_MAX = 100;

/** 表单默认执行时间 */
export const AUTO_TASK_DEFAULT_TIME = '09:00';

/** 翻译函数（由调用方注入，保持纯函数不依赖 i18n 运行时） */
export type AutoTaskTranslator = (
  key: string,
  params?: Record<string, number | string>,
) => string;

/** 列表综合状态（前端派生，不落库、不新增字典） */
export type AutoTaskStatusKey =
  'enabled' | 'executorMissing' | 'manual' | 'paused' | 'pending';

const statusColors: Record<AutoTaskStatusKey, string> = {
  enabled: 'success',
  executorMissing: 'error',
  manual: 'default',
  paused: 'warning',
  pending: 'processing',
};

/** 综合状态 → 语义 Tag 颜色 */
export function autoTaskStatusColor(status: AutoTaskStatusKey): string {
  return statusColors[status];
}

/** 综合状态文案 */
export function autoTaskStatusLabel(
  status: AutoTaskStatusKey,
  t: AutoTaskTranslator,
): string {
  return t(`${AUTO_TASK_MESSAGE_NS}.status.${status}`);
}

/**
 * 状态派生按优先级判定：执行器未开放 → 已暂停 → 仅手动 → 待收敛 → 已启用。
 * 来源为列表 DTO 的 syncState / paused / triggerType。
 */
export function deriveAutoTaskStatus(
  task: Pick<AiAutoTask, 'paused' | 'syncState' | 'triggerType'>,
): AutoTaskStatusKey {
  if (task.syncState === 'executorMissing') {
    return 'executorMissing';
  }
  if (task.paused) {
    return 'paused';
  }
  if (task.triggerType === 'manual') {
    return 'manual';
  }
  if (task.syncState === 'pending') {
    return 'pending';
  }
  return 'enabled';
}

/** 星期几文案（weekDay 1=周一 ~ 7=周日） */
export function weekdayLabel(day: number, t: AutoTaskTranslator): string {
  const safe = Number.isInteger(day) && day >= 1 && day <= 7 ? day : 1;
  return t(`${AUTO_TASK_MESSAGE_NS}.weekday.${safe}`);
}

/** 执行计划人话格式化（列表列与摘要句共用） */
export function formatSchedule(
  schedule: AiAutoTaskSchedule | null | undefined,
  t: AutoTaskTranslator,
): string {
  if (!schedule) {
    return '';
  }
  switch (schedule.kind) {
    case 'custom':
      return t(`${AUTO_TASK_MESSAGE_NS}.schedule.custom`, {
        cron: schedule.customCron ?? '',
      });
    case 'daily':
      return t(`${AUTO_TASK_MESSAGE_NS}.schedule.daily`, {
        time: schedule.time ?? '',
      });
    case 'manual':
      return t(`${AUTO_TASK_MESSAGE_NS}.schedule.manual`);
    case 'monthly':
      return t(`${AUTO_TASK_MESSAGE_NS}.schedule.monthly`, {
        day: schedule.dayOfMonth ?? 1,
        time: schedule.time ?? '',
      });
    case 'weekly':
      return t(`${AUTO_TASK_MESSAGE_NS}.schedule.weekly`, {
        day: weekdayLabel(schedule.weekDay ?? 1, t),
        time: schedule.time ?? '',
      });
    default:
      return schedule.customCron ?? '';
  }
}

/** 表单模型（弹窗创建/编辑共用） */
export interface AutoTaskFormModel {
  jobId?: string;
  jobName: string;
  description: string;
  agentId: string;
  taskPrompt: string;
  runIdentity: 'creator' | 'system';
  maxTurns: null | number;
  budgetTokens: null | number;
  timeoutSeconds: null | number;
  writeToolWhitelist: string[];
  recipientUserIds: string[];
  retryOnFailure: boolean;
  scheduleKind: AiAutoTaskScheduleKind;
  time: string;
  weekDay: number;
  dayOfMonth: number;
  customCron: string;
}

/** 新建表单默认值：每天 09:00、创建者身份、默认推送给当前用户（无当前用户时为空） */
export function createEmptyAutoTaskForm(
  defaultRecipientId?: string,
): AutoTaskFormModel {
  return {
    agentId: '',
    budgetTokens: null,
    customCron: '',
    dayOfMonth: 1,
    description: '',
    jobName: '',
    maxTurns: null,
    recipientUserIds: defaultRecipientId ? [defaultRecipientId] : [],
    retryOnFailure: false,
    runIdentity: 'creator',
    scheduleKind: 'daily',
    taskPrompt: '',
    time: AUTO_TASK_DEFAULT_TIME,
    timeoutSeconds: null,
    weekDay: 1,
    writeToolWhitelist: [],
  };
}

function normalizeScheduleKind(kind: string): AiAutoTaskScheduleKind {
  return kind === 'daily' ||
    kind === 'weekly' ||
    kind === 'monthly' ||
    kind === 'custom' ||
    kind === 'manual'
    ? kind
    : 'custom';
}

/** 编辑回填：直接取列表行结构，不再反解析 jobParams / Cron */
export function autoTaskFormFromRecord(task: AiAutoTask): AutoTaskFormModel {
  const kind = normalizeScheduleKind(task.schedule?.kind ?? 'custom');
  return {
    agentId: task.agentId ?? '',
    budgetTokens: task.budgetTokens ?? null,
    customCron:
      kind === 'custom'
        ? (task.schedule?.customCron ?? task.cronExpression ?? '')
        : '',
    dayOfMonth: task.schedule?.dayOfMonth ?? 1,
    description: task.description ?? '',
    jobId: task.jobId,
    jobName: task.jobName,
    maxTurns: task.maxTurns ?? null,
    recipientUserIds: [...(task.recipientUserIds ?? [])],
    retryOnFailure: task.retryOnFailure,
    runIdentity: task.runIdentity === 'system' ? 'system' : 'creator',
    scheduleKind: kind,
    taskPrompt: task.taskPrompt ?? '',
    time: task.schedule?.time ?? AUTO_TASK_DEFAULT_TIME,
    timeoutSeconds: task.timeoutSeconds ?? null,
    weekDay: task.schedule?.weekDay ?? 1,
    writeToolWhitelist: [...(task.writeToolWhitelist ?? [])],
  };
}

/** 表单模型 → 执行计划结构（仅携带当前类型字段） */
export function buildAutoTaskSchedule(
  model: AutoTaskFormModel,
): AiAutoTaskSchedule {
  switch (model.scheduleKind) {
    case 'custom':
      return { customCron: model.customCron.trim(), kind: 'custom' };
    case 'daily':
      return { kind: 'daily', time: model.time };
    case 'manual':
      return { kind: 'manual' };
    case 'monthly':
      return {
        dayOfMonth: model.dayOfMonth,
        kind: 'monthly',
        time: model.time,
      };
    case 'weekly':
      return { kind: 'weekly', time: model.time, weekDay: model.weekDay };
  }
}

/** 表单模型 → 结构化请求体（agentId / recipientUserIds 始终为字符串） */
export function toAutoTaskBo(
  model: AutoTaskFormModel,
  paused: boolean,
): AiAutoTaskBo {
  return {
    agentId: model.agentId || null,
    budgetTokens: model.budgetTokens ?? null,
    description: model.description.trim() || null,
    jobName: model.jobName.trim(),
    maxTurns: model.maxTurns ?? null,
    recipientUserIds: [...model.recipientUserIds],
    retryOnFailure: model.retryOnFailure,
    runIdentity: model.runIdentity,
    schedule: buildAutoTaskSchedule(model),
    taskPrompt: model.taskPrompt.trim(),
    timeoutSeconds: model.timeoutSeconds ?? null,
    writeToolWhitelist:
      model.runIdentity === 'system' ? [] : [...model.writeToolWhitelist],
    paused,
  };
}

/** 表单字段 */
export type AutoTaskFormField =
  | 'agentId'
  | 'budgetTokens'
  | 'description'
  | 'jobName'
  | 'maxTurns'
  | 'recipientUserIds'
  | 'schedule'
  | 'taskPrompt'
  | 'timeoutSeconds'
  | 'writeToolWhitelist';

export interface AutoTaskFormError {
  field: AutoTaskFormField;
  /** 完整 i18n key，调用方可直接 t(messageKey, params) */
  messageKey: string;
  params?: Record<string, number | string>;
}

const TIME_PATTERN = /^([01]\d|2[0-3]):[0-5]\d$/;
const NS = AUTO_TASK_MESSAGE_NS;

function isIntegerInRange(
  value: null | number | undefined,
  min: number,
  max: number,
): boolean {
  return (
    typeof value === 'number' &&
    Number.isInteger(value) &&
    value >= min &&
    value <= max
  );
}

/**
 * 保存前本地校验：必填、长度、取值范围、执行计划、system 不可带写白名单、总开关与候选智能体。
 * 后端仍是最终校验权威，这里只拦能在表单内拦的错误并定位到字段。
 */
export function validateAutoTaskForm(
  model: AutoTaskFormModel,
  options: AiAutoTaskOptions,
): AutoTaskFormError[] {
  const errors: AutoTaskFormError[] = [];
  const { limits } = options;

  const jobName = model.jobName.trim();
  if (!jobName) {
    errors.push({
      field: 'jobName',
      messageKey: `${NS}.validate.jobNameRequired`,
    });
  } else if (jobName.length > limits.jobNameMaxChars) {
    errors.push({
      field: 'jobName',
      messageKey: `${NS}.validate.jobNameTooLong`,
      params: { max: limits.jobNameMaxChars },
    });
  }

  if (!model.agentId) {
    errors.push({
      field: 'agentId',
      messageKey: `${NS}.validate.agentRequired`,
    });
  } else if (!options.agents.some((agent) => agent.id === model.agentId)) {
    errors.push({
      field: 'agentId',
      messageKey: `${NS}.validate.agentUnavailable`,
    });
  }

  const taskPrompt = model.taskPrompt.trim();
  if (!taskPrompt) {
    errors.push({
      field: 'taskPrompt',
      messageKey: `${NS}.validate.promptRequired`,
    });
  } else if (taskPrompt.length > limits.taskPromptMaxChars) {
    errors.push({
      field: 'taskPrompt',
      messageKey: `${NS}.validate.promptTooLong`,
      params: { max: limits.taskPromptMaxChars },
    });
  }

  const scheduleError = validateSchedule(model);
  if (scheduleError) {
    errors.push(scheduleError);
  }

  if (
    model.maxTurns !== null &&
    !isIntegerInRange(model.maxTurns, limits.maxTurnsMin, limits.maxTurnsMax)
  ) {
    errors.push({
      field: 'maxTurns',
      messageKey: `${NS}.validate.maxTurnsRange`,
      params: { max: limits.maxTurnsMax, min: limits.maxTurnsMin },
    });
  }

  if (
    model.timeoutSeconds !== null &&
    !isIntegerInRange(
      model.timeoutSeconds,
      limits.timeoutSecondsMin,
      limits.timeoutSecondsMax,
    )
  ) {
    errors.push({
      field: 'timeoutSeconds',
      messageKey: `${NS}.validate.timeoutRange`,
      params: {
        max: limits.timeoutSecondsMax,
        min: limits.timeoutSecondsMin,
      },
    });
  }

  if (
    model.budgetTokens !== null &&
    !isIntegerInRange(model.budgetTokens, 0, Number.MAX_SAFE_INTEGER)
  ) {
    errors.push({
      field: 'budgetTokens',
      messageKey: `${NS}.validate.budgetInvalid`,
    });
  }

  if (model.runIdentity === 'system' && model.writeToolWhitelist.length > 0) {
    errors.push({
      field: 'writeToolWhitelist',
      messageKey: `${NS}.validate.systemWhitelistForbidden`,
    });
  } else if (model.writeToolWhitelist.length > limits.maxWriteToolWhitelist) {
    errors.push({
      field: 'writeToolWhitelist',
      messageKey: `${NS}.validate.whitelistMax`,
      params: { max: limits.maxWriteToolWhitelist },
    });
  }

  if (model.recipientUserIds.length > limits.maxRecipientUserIds) {
    errors.push({
      field: 'recipientUserIds',
      messageKey: `${NS}.validate.recipientMax`,
      params: { max: limits.maxRecipientUserIds },
    });
  }

  if (model.description.length > limits.descriptionMaxChars) {
    errors.push({
      field: 'description',
      messageKey: `${NS}.validate.descriptionTooLong`,
      params: { max: limits.descriptionMaxChars },
    });
  }

  return errors;
}

function validateSchedule(model: AutoTaskFormModel): AutoTaskFormError | null {
  switch (model.scheduleKind) {
    case 'custom': {
      const cron = model.customCron.trim();
      if (!cron) {
        return {
          field: 'schedule',
          messageKey: `${NS}.validate.cronRequired`,
        };
      }
      if (cron.length > AUTO_TASK_CRON_MAX || !isValidQuartzCron(cron)) {
        return {
          field: 'schedule',
          messageKey: `${NS}.validate.cronInvalid`,
        };
      }
      return null;
    }
    case 'daily':
    case 'monthly':
    case 'weekly': {
      if (!TIME_PATTERN.test(model.time)) {
        return {
          field: 'schedule',
          messageKey: `${NS}.validate.timeInvalid`,
        };
      }
      if (
        model.scheduleKind === 'weekly' &&
        !isIntegerInRange(model.weekDay, 1, 7)
      ) {
        return {
          field: 'schedule',
          messageKey: `${NS}.validate.weekdayInvalid`,
        };
      }
      if (
        model.scheduleKind === 'monthly' &&
        !isIntegerInRange(model.dayOfMonth, 1, 31)
      ) {
        return {
          field: 'schedule',
          messageKey: `${NS}.validate.monthInvalid`,
        };
      }
      return null;
    }
    case 'manual':
      return null;
    default:
      return {
        field: 'schedule',
        messageKey: `${NS}.validate.scheduleInvalid`,
      };
  }
}

export interface AutoTaskSummaryInput {
  agentName: string;
  scheduleText: string;
  prompt: string;
  recipientNames: string[];
}

/** 保存前摘要句："每天 09:00 由【巡检助手】执行「…」，结果推送给张三、李四。" */
export function buildAutoTaskSummary(
  input: AutoTaskSummaryInput,
  t: AutoTaskTranslator,
): string {
  const prompt = input.prompt.trim();
  const excerpt =
    prompt.length > 20
      ? `${prompt.slice(0, 20)}…`
      : prompt || t(`${NS}.summary.emptyPrompt`);
  const recipients =
    input.recipientNames.length > 0
      ? input.recipientNames.join(t(`${NS}.summary.separator`))
      : t(`${NS}.summary.creatorFallback`);
  return t(`${NS}.summary.template`, {
    agent: input.agentName || t(`${NS}.summary.emptyAgent`),
    prompt: excerpt,
    recipients,
    schedule: input.scheduleText,
  });
}

type ErrorKeywordRow = readonly [
  keyword: string,
  field: AutoTaskFormField | null,
  messageKey: string,
];

const errorKeywordRows = errorKeywords as unknown as readonly ErrorKeywordRow[];

export interface AutoTaskErrorMapping {
  field: AutoTaskFormField | null;
  /** 映射后的友好文案 key；未命中返回 null 由调用方展示后端/网络原文 */
  messageKey: null | string;
}

/**
 * 后端中文错误 → 表单字段与友好文案：
 * 关键词逐字对齐后端 DomainException 文案（数据放在 JSON 中避免文案扫描）。
 */
export function mapAutoTaskError(message: string): AutoTaskErrorMapping {
  const row = errorKeywordRows.find(([keyword]) => message.includes(keyword));
  if (!row) {
    return { field: null, messageKey: null };
  }
  return { field: row[1], messageKey: `${NS}.errors.${row[2]}` };
}

/** 未识别异常提取可读文案，失败时回退默认提示 */
export function autoTaskErrorMessage(
  caught: unknown,
  fallback: string,
): string {
  return caught instanceof Error && caught.message ? caught.message : fallback;
}
