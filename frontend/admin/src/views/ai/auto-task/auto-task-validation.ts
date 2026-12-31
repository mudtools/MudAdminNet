import type { AiAutoTaskOptions } from '@mud/contracts/ai';

import type { AutoTaskTranslator } from './auto-task';
import type { AutoTaskFormModel } from './auto-task-form';

import { isValidQuartzCron } from '@mud/foundation/utils';

import { AUTO_TASK_CRON_MAX, AUTO_TASK_MESSAGE_NS as NS } from './auto-task';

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

/** 校验结果 → 字段错误文案表（同字段保留首个错误） */
export function formatAutoTaskErrors(
  errors: AutoTaskFormError[],
  t: AutoTaskTranslator,
): Partial<Record<AutoTaskFormField, string>> {
  const next: Partial<Record<AutoTaskFormField, string>> = {};
  for (const error of errors) {
    if (!next[error.field]) {
      next[error.field] = t(error.messageKey, error.params);
    }
  }
  return next;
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
