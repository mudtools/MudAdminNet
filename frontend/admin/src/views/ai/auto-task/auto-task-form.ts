import type {
  AiAutoTask,
  AiAutoTaskBo,
  AiAutoTaskSchedule,
  AiAutoTaskScheduleKind,
} from '@mud/contracts/ai';

import type { AutoTaskTranslator } from './auto-task';

import {
  AUTO_TASK_DEFAULT_TIME,
  formatSchedule,
  AUTO_TASK_MESSAGE_NS as NS,
} from './auto-task';

/** 执行计划表单分区字段（独立组件与完整表单模型共用） */
export interface AutoTaskScheduleParts {
  scheduleKind: AiAutoTaskScheduleKind;
  time: string;
  weekDay: number;
  dayOfMonth: number;
  customCron: string;
}

/** 表单模型（弹窗创建/编辑共用） */
export interface AutoTaskFormModel extends AutoTaskScheduleParts {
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

/** 计划字段 → 执行计划结构（仅携带当前类型字段） */
export function buildAutoTaskSchedule(
  parts: AutoTaskScheduleParts,
): AiAutoTaskSchedule {
  switch (parts.scheduleKind) {
    case 'custom':
      return { customCron: parts.customCron.trim(), kind: 'custom' };
    case 'daily':
      return { kind: 'daily', time: parts.time };
    case 'manual':
      return { kind: 'manual' };
    case 'monthly':
      return {
        dayOfMonth: parts.dayOfMonth,
        kind: 'monthly',
        time: parts.time,
      };
    case 'weekly':
      return { kind: 'weekly', time: parts.time, weekDay: parts.weekDay };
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

/** 表单当前状态 → 保存前摘要句（智能体名、接收人标签由调用方解析） */
export function buildAutoTaskFormSummary(
  model: AutoTaskFormModel,
  agentName: string,
  recipientLabels: Record<string, string>,
  t: AutoTaskTranslator,
): string {
  const scheduleText =
    model.scheduleKind === 'custom' && !model.customCron.trim()
      ? ''
      : formatSchedule(buildAutoTaskSchedule(model), t);
  const recipientNames = model.recipientUserIds.map(
    (id) => recipientLabels[id] ?? id,
  );
  return buildAutoTaskSummary(
    {
      agentName,
      prompt: model.taskPrompt,
      recipientNames,
      scheduleText,
    },
    t,
  );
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
