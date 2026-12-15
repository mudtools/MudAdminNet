import type {
  CustomJobExecutor,
  CustomJobRequest,
  JobInfo,
} from '@/api/monitor/job/model';

import { isValidQuartzCron } from '@mud/foundation/utils';

import jobErrorKeywords from './job-error-keywords.json';

/** 自定义任务表单的字段上限与范围（与服务端 SysJobCommandRules/实体一致） */
export const JOB_FORM_LIMITS = {
  cronMax: 100,
  descriptionMax: 200,
  intervalMax: 2592000,
  intervalMin: 10,
  jobNameMax: 64,
  paramsMax: 2000,
  retryIntervalMax: 3600,
  retryIntervalMin: 1,
  retryTimesMax: 10,
} as const;

export type JobTriggerType = 'cron' | 'interval' | 'manual';

/** 表单校验文案的 i18n 命名空间（与 foundation 语言包 monitor/scheduler.json 对齐） */
export const JOB_FORM_MESSAGE_NS = 'pages.monitor.scheduler.job.form';

export interface JobFormModel {
  jobId?: string;
  jobName: string;
  executorName: string;
  triggerType: JobTriggerType;
  cronExpression: string;
  intervalSeconds?: null | number;
  jobParams: string;
  maxRetryTimes?: null | number;
  retryInterval?: null | number;
  description: string;
  paused: boolean;
}

export function createEmptyJobForm(): JobFormModel {
  return {
    cronExpression: '',
    description: '',
    executorName: '',
    intervalSeconds: null,
    jobName: '',
    jobParams: '',
    maxRetryTimes: null,
    paused: false,
    retryInterval: null,
    triggerType: 'cron',
  };
}

/** 由列表行还原表单模型：展示名优先，兼容无 jobId 的系统行（不会进入编辑） */
export function jobFormFromRecord(row: JobInfo): JobFormModel {
  return {
    jobId: row.jobId ?? undefined,
    jobName: row.displayName ?? row.name,
    executorName: row.executor,
    triggerType: (row.triggerType as JobTriggerType) ?? 'manual',
    cronExpression: row.cron ?? '',
    intervalSeconds: row.intervalSeconds ?? null,
    jobParams: row.jobParams ?? '',
    maxRetryTimes: row.maxRetryTimes ?? null,
    retryInterval: row.retryInterval ?? null,
    description: row.description ?? '',
    paused: !!row.paused,
  };
}

/**
 * 切换触发方式时清空无关计划字段，避免残留值被误提交或触发后端互斥校验；
 * manual 同时清空 Cron 与固定间隔。
 */
export function clearJobTriggerFields(
  model: JobFormModel,
  triggerType: JobTriggerType,
): void {
  model.triggerType = triggerType;
  if (triggerType !== 'cron') {
    model.cronExpression = '';
  }
  if (triggerType !== 'interval') {
    model.intervalSeconds = null;
  }
}

/** 表单模型转提交载荷：仅携带当前触发方式的计划字段 */
export function toCustomJobRequest(model: JobFormModel): CustomJobRequest {
  return {
    cronExpression:
      model.triggerType === 'cron' ? model.cronExpression.trim() : null,
    description: model.description?.trim() || null,
    executorName: model.executorName,
    intervalSeconds:
      model.triggerType === 'interval' ? (model.intervalSeconds ?? null) : null,
    jobId: model.jobId ?? null,
    jobName: model.jobName.trim(),
    jobParams: model.jobParams ?? '',
    maxRetryTimes: model.maxRetryTimes ?? null,
    paused: model.paused,
    retryInterval: model.retryInterval ?? null,
    triggerType: model.triggerType,
  };
}

/** 提取后端/网络错误文案，失败时回退默认提示 */
export function errorMessage(caught: unknown, fallback: string): string {
  return caught instanceof Error && caught.message ? caught.message : fallback;
}

export interface JobFormError {
  field: string;
  messageKey: string;
  params?: Record<string, number | string>;
}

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
 * 表单本地校验：必填、长度、取值范围、Cron 语法、执行器存在性与参数必填。
 * messageKey 为 i18n key（相对传入 ns），由调用方翻译后落到字段错误。
 */
export function validateJobForm(
  model: JobFormModel,
  executors: CustomJobExecutor[],
  ns = JOB_FORM_MESSAGE_NS,
): JobFormError[] {
  const errors: JobFormError[] = [];
  const limits = JOB_FORM_LIMITS;

  const jobName = model.jobName.trim();
  if (!jobName) {
    errors.push({ field: 'jobName', messageKey: `${ns}.required` });
  } else if (jobName.length > limits.jobNameMax) {
    errors.push({
      field: 'jobName',
      messageKey: `${ns}.nameRange`,
      params: { max: limits.jobNameMax },
    });
  }

  if (!model.executorName) {
    errors.push({ field: 'executorName', messageKey: `${ns}.required` });
  } else if (!executors.some((item) => item.name === model.executorName)) {
    errors.push({ field: 'executorName', messageKey: `${ns}.required` });
  }

  if (model.triggerType === 'cron') {
    const cron = model.cronExpression.trim();
    if (!cron) {
      errors.push({ field: 'cronExpression', messageKey: `${ns}.required` });
    } else if (cron.length > limits.cronMax) {
      errors.push({
        field: 'cronExpression',
        messageKey: `${ns}.invalidCron`,
      });
    } else if (!isValidQuartzCron(cron)) {
      errors.push({
        field: 'cronExpression',
        messageKey: `${ns}.invalidCron`,
      });
    }
  }

  if (model.triggerType === 'interval') {
    const seconds = model.intervalSeconds;
    if (seconds === null || seconds === undefined) {
      errors.push({ field: 'intervalSeconds', messageKey: `${ns}.required` });
    } else if (
      !isIntegerInRange(seconds, limits.intervalMin, limits.intervalMax)
    ) {
      errors.push({
        field: 'intervalSeconds',
        messageKey: `${ns}.intervalRange`,
        params: { max: limits.intervalMax, min: limits.intervalMin },
      });
    }
  }

  const executor = executors.find((item) => item.name === model.executorName);
  const params = model.jobParams.trim();
  if (params.length > limits.paramsMax) {
    errors.push({
      field: 'jobParams',
      messageKey: `${ns}.paramsTooLong`,
      params: { max: limits.paramsMax },
    });
  } else if (executor?.paramsRequired && !params) {
    errors.push({ field: 'jobParams', messageKey: `${ns}.required` });
  }

  if (
    model.maxRetryTimes !== null &&
    model.maxRetryTimes !== undefined &&
    !isIntegerInRange(model.maxRetryTimes, 0, limits.retryTimesMax)
  ) {
    errors.push({
      field: 'maxRetryTimes',
      messageKey: `${ns}.retryRange`,
      params: { max: limits.retryTimesMax },
    });
  }

  if (
    model.retryInterval !== null &&
    model.retryInterval !== undefined &&
    !isIntegerInRange(
      model.retryInterval,
      limits.retryIntervalMin,
      limits.retryIntervalMax,
    )
  ) {
    errors.push({
      field: 'retryInterval',
      messageKey: `${ns}.retryIntervalRange`,
      params: {
        max: limits.retryIntervalMax,
        min: limits.retryIntervalMin,
      },
    });
  }

  if (model.description.length > limits.descriptionMax) {
    errors.push({
      field: 'description',
      messageKey: `${ns}.descTooLong`,
      params: { max: limits.descriptionMax },
    });
  }

  return errors;
}

/** 必填文案中 {field} 占位符对应的字段标签 key（相对 form 命名空间） */
const jobFormFieldLabelKeys: Record<string, string> = {
  cronExpression: 'cronExpression',
  description: 'description',
  executorName: 'executorName',
  intervalSeconds: 'intervalSeconds',
  jobName: 'jobName',
  jobParams: 'jobParams',
  maxRetryTimes: 'maxRetryTimes',
  retryInterval: 'retryInterval',
};

/**
 * 把校验文案里的 {field} 替换为字段标签；translate 由调用方注入，保持本模块不依赖 i18n 运行时。
 */
export function fillJobFormErrorField(
  message: string,
  field: string,
  translate: (key: string) => string,
): string {
  const labelKey = jobFormFieldLabelKeys[field];
  if (!labelKey || !message.includes('{field}')) {
    return message;
  }

  return message.replaceAll(
    '{field}',
    translate(`${JOB_FORM_MESSAGE_NS}.${labelKey}`),
  );
}

// 关键词必须与后端 DomainException 中文文案逐字对齐（跨端契约，不做词条化），故独立为数据文件规避文案扫描
const errorFieldKeywords = jobErrorKeywords as unknown as readonly (readonly [
  string,
  string,
])[];

/**
 * 把服务端返回的中文错误消息映射到字段（字段级优先）；
 * 无法识别时返回 null，由调用方全局提示。
 */
export function matchJobFormErrorField(message: string): null | string {
  return (
    errorFieldKeywords.find(([keyword]) => message.includes(keyword))?.[1] ??
    null
  );
}
