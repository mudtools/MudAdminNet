import type {
  CustomJobExecutor,
  CustomJobRequest,
  JobInfo,
} from '@/api/monitor/job/model';

import { $t } from '@/locales';
import { isValidQuartzCron } from '@mud/foundation/utils';

import jobErrorKeywords from './job-error-keywords.json';

/** 自定义任务表单的字段上限与范围（与服务端 SysJobCommandRules/实体一致） */
export const JOB_FORM_LIMITS = {
  cronMax: 100,
  descriptionMax: 200,
  intervalMax: 2592000,
  intervalMin: 10,
  jobNameMax: 64,
  paramsMax: 20000,
  retryIntervalMax: 3600,
  retryIntervalMin: 1,
  retryTimesMax: 10,
} as const;

export type JobTriggerType = 'cron' | 'interval' | 'manual';

/** 执行历史任务预筛（来自「任务」或「概览-失败 Top5」下钻，jobGroup 精确匹配避免同名任务串数据） */
export interface JobLogFilter {
  jobGroup?: string;
  jobName?: string;
}

export interface JobFilterValues {
  group?: string;
  keyword?: string;
  status?: string;
}

export type JobStatusFilter =
  | 'blocked'
  | 'complete'
  | 'error'
  | 'manualOnly'
  | 'paused'
  | 'running'
  | 'unregistered';

/** 判断任务是否命中状态筛选（与列表状态列展示口径一致） */
export function jobMatchesStatus(row: JobInfo, status?: string): boolean {
  const normal = row.registered && row.manageable && row.scheduled;
  const abnormal = ['BLOCKED', 'COMPLETE', 'ERROR'].includes(
    row.triggerState ?? '',
  );
  switch (status) {
    case 'blocked':
      return normal && row.triggerState === 'BLOCKED';
    case 'complete':
      return normal && row.triggerState === 'COMPLETE';
    case 'error':
      return normal && row.triggerState === 'ERROR';
    case 'manualOnly':
      return row.registered && row.manageable && !row.scheduled;
    case 'paused':
      return normal && !!row.paused && !abnormal;
    case 'running':
      return normal && !row.paused && !abnormal;
    case 'unregistered':
      return !row.registered;
    default:
      return true;
  }
}

/** 任务列表客户端筛选：关键词匹配任务名/展示名/说明，分组精确匹配，状态按展示口径 */
export function filterJobs(
  rows: JobInfo[],
  values: JobFilterValues,
): JobInfo[] {
  const keyword = (values.keyword ?? '').trim().toLowerCase();
  const group = (values.group ?? '').trim();
  const status = (values.status ?? '').trim();
  return rows.filter((row) => {
    if (keyword) {
      const haystack =
        `${row.name} ${row.displayName ?? ''} ${row.description ?? ''}`.toLowerCase();
      if (!haystack.includes(keyword)) {
        return false;
      }
    }
    if (group && row.group !== group) {
      return false;
    }
    return jobMatchesStatus(row, status);
  });
}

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

export interface JobParamsSchemaIssue {
  message: string;
  path: string;
}

type JsonObject = Record<string, unknown>;

function isJsonObject(value: unknown): value is JsonObject {
  return typeof value === 'object' && value !== null && !Array.isArray(value);
}

function matchesJsonType(expected: string, value: unknown): boolean {
  switch (expected) {
    case 'array':
      return Array.isArray(value);
    case 'boolean':
      return typeof value === 'boolean';
    case 'integer':
      return typeof value === 'number' && Number.isInteger(value);
    case 'number':
      return typeof value === 'number' && Number.isFinite(value);
    case 'object':
      return isJsonObject(value);
    case 'string':
      return typeof value === 'string';
    default:
      return true;
  }
}

function validateSchemaValue(
  rule: unknown,
  value: unknown,
  path: string,
): JobParamsSchemaIssue[] {
  if (!isJsonObject(rule)) {
    return [];
  }
  const issues: JobParamsSchemaIssue[] = [];
  if (typeof rule.type === 'string' && !matchesJsonType(rule.type, value)) {
    issues.push({
      message: $t('pages.monitor.scheduler.job.form.paramsSchemaType', {
        path,
        type: rule.type,
      }),
      path,
    });
    return issues;
  }
  if (typeof value === 'string') {
    if (typeof rule.pattern === 'string') {
      try {
        if (!new RegExp(rule.pattern).test(value)) {
          issues.push({
            message: $t(
              'pages.monitor.scheduler.job.form.paramsSchemaPattern',
              {
                path,
                pattern: rule.pattern,
              },
            ),
            path,
          });
        }
      } catch {
        // 非法正则交由服务端/注册期自检拦截，表单侧不误报
      }
    }
  }
  if (typeof value === 'number') {
    if (typeof rule.minimum === 'number' && value < rule.minimum) {
      issues.push({
        message: $t('pages.monitor.scheduler.job.form.paramsSchemaMinimum', {
          min: rule.minimum,
          path,
        }),
        path,
      });
    }
    if (typeof rule.maximum === 'number' && value > rule.maximum) {
      issues.push({
        message: $t('pages.monitor.scheduler.job.form.paramsSchemaMaximum', {
          max: rule.maximum,
          path,
        }),
        path,
      });
    }
  }
  if (Array.isArray(rule.enum)) {
    const allowed = rule.enum.map((item) =>
      typeof item === 'string' ? item : String(item),
    );
    const actual = typeof value === 'string' ? value : String(value);
    if (!allowed.includes(actual)) {
      issues.push({
        message: $t('pages.monitor.scheduler.job.form.paramsSchemaEnum', {
          allowed: allowed.join(' / '),
          path,
        }),
        path,
      });
    }
  }
  return issues;
}

/**
 * 执行器参数语义契约校验（与服务端 JobParameterSchemaValidator 同一子集）：
 * 支持 type/properties/required/enum/minimum/maximum/pattern/additionalProperties=false。
 */
export function validateJobParamsSchema(
  schemaJson: string,
  jobParams: string,
): JobParamsSchemaIssue[] {
  let schema: unknown;
  try {
    schema = JSON.parse(schemaJson);
  } catch {
    return [
      {
        message: $t('pages.monitor.scheduler.job.form.paramsSchemaNotJson'),
        path: '$',
      },
    ];
  }
  if (!isJsonObject(schema)) {
    return [
      {
        message: $t(
          'pages.monitor.scheduler.job.form.paramsSchemaRootNotObject',
        ),
        path: '$',
      },
    ];
  }

  let parameters: unknown = {};
  if (jobParams.trim()) {
    try {
      parameters = JSON.parse(jobParams);
    } catch {
      return [
        {
          message: $t('pages.monitor.scheduler.job.form.paramsSchemaNotObject'),
          path: '$',
        },
      ];
    }
  }
  if (!isJsonObject(parameters)) {
    return [
      {
        message: $t('pages.monitor.scheduler.job.form.paramsSchemaNotObject'),
        path: '$',
      },
    ];
  }

  const issues: JobParamsSchemaIssue[] = [];
  if (schema.additionalProperties === false) {
    const allowed = isJsonObject(schema.properties)
      ? new Set(Object.keys(schema.properties))
      : new Set<string>();
    for (const name of Object.keys(parameters)) {
      if (!allowed.has(name)) {
        issues.push({
          message: $t('pages.monitor.scheduler.job.form.paramsSchemaExtraKey', {
            name,
          }),
          path: `$.${name}`,
        });
      }
    }
  }
  if (Array.isArray(schema.required)) {
    for (const name of schema.required) {
      if (typeof name === 'string' && !(name in parameters)) {
        issues.push({
          message: $t(
            'pages.monitor.scheduler.job.form.paramsSchemaMissingRequired',
            { name },
          ),
          path: `$.${name}`,
        });
      }
    }
  }
  if (isJsonObject(schema.properties)) {
    for (const [name, rule] of Object.entries(schema.properties)) {
      if (name in parameters) {
        issues.push(
          ...validateSchemaValue(rule, parameters[name], `$.${name}`),
        );
      }
    }
  }
  return issues;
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
  } else if (executor?.paramsSchema) {
    const issues = validateJobParamsSchema(executor.paramsSchema, params);
    if (issues.length > 0) {
      errors.push({
        field: 'jobParams',
        messageKey: `${ns}.paramsSchemaInvalid`,
        params: {
          detail: issues
            .map((item) => `${item.path} ${item.message}`)
            .join('；'),
        },
      });
    }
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
