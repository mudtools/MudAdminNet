import type { CustomJobExecutor, JobInfo } from '@/api/monitor/job/model';

import { describe, expect, it } from 'vitest';

import {
  clearJobTriggerFields,
  createEmptyJobForm,
  fillJobFormErrorField,
  JOB_FORM_LIMITS,
  JOB_FORM_MESSAGE_NS,
  jobFormFromRecord,
  matchJobFormErrorField,
  toCustomJobRequest,
  validateJobForm,
  validateJobParamsSchema,
} from '../shared';

const executor = (
  name: string,
  paramsRequired = false,
  paramsSchema: null | string = null,
): CustomJobExecutor => ({
  name,
  description: `${name} 描述`,
  paramsHint: paramsRequired ? '{"days":"保留天数"}' : '',
  paramsRequired,
  paramsSchema,
});

const retentionSchema =
  '{"type":"object","additionalProperties":false,"required":["days"],"properties":{"days":{"type":"integer","minimum":1},"mode":{"type":"string","enum":["fast","slow"]}}}';

const openExecutors: CustomJobExecutor[] = [
  executor('demoJobClean'),
  executor('docRecycleCleanup', true, retentionSchema),
];

function customJob(overrides: Partial<JobInfo> = {}): JobInfo {
  return {
    cron: '0 0 9 * * ?',
    description: '每日清理',
    executor: 'demoJobClean',
    group: 'custom',
    jobId: '1761900000000000001',
    jobKey: 'custom-1761900000000000001',
    jobParams: '',
    manageable: true,
    maxRetryTimes: 0,
    name: 'custom-1761900000000000001',
    nextFireTime: null,
    paused: false,
    registered: true,
    retryInterval: 1,
    scheduled: true,
    source: 'custom',
    syncState: 'synced',
    triggerType: 'cron',
    ...overrides,
  };
}

describe('自定义任务表单模型', () => {
  it('空表单默认 Cron 触发且不暂停', () => {
    const model = createEmptyJobForm();
    expect(model.triggerType).toBe('cron');
    expect(model.paused).toBe(false);
    expect(model.maxRetryTimes).toBeNull();
    expect(model.retryInterval).toBeNull();
  });

  it('从列表行还原表单：展示名优先并透传 jobId', () => {
    const model = jobFormFromRecord(
      customJob({ displayName: '日志清理', jobParams: '{"a":1}' }),
    );
    expect(model.jobId).toBe('1761900000000000001');
    expect(model.jobName).toBe('日志清理');
    expect(model.executorName).toBe('demoJobClean');
    expect(model.jobParams).toBe('{"a":1}');

    const fallback = jobFormFromRecord(customJob());
    expect(fallback.jobName).toBe('custom-1761900000000000001');
  });

  it('切换触发方式清空无关计划字段', () => {
    const model = jobFormFromRecord(customJob());
    clearJobTriggerFields(model, 'interval');
    expect(model.cronExpression).toBe('');
    expect(model.intervalSeconds).toBeNull();

    model.intervalSeconds = 60;
    clearJobTriggerFields(model, 'manual');
    expect(model.intervalSeconds).toBeNull();
    expect(model.triggerType).toBe('manual');
  });

  it('提交载荷只携带当前触发方式的计划字段', () => {
    const request = toCustomJobRequest(
      jobFormFromRecord(
        customJob({
          cron: null,
          displayName: '日志清理',
          intervalSeconds: 60,
          triggerType: 'interval',
        }),
      ),
    );
    expect(request.cronExpression).toBeNull();
    expect(request.intervalSeconds).toBe(60);
    expect(request.jobId).toBe('1761900000000000001');
    expect(request.jobName).toBe('日志清理');
  });
});

describe('自定义任务表单校验', () => {
  it('空表单报告名称/执行器/Cron 必填，文案命名空间指向 form', () => {
    const errors = validateJobForm(createEmptyJobForm(), openExecutors);
    expect(errors.map((item) => item.field)).toEqual([
      'jobName',
      'executorName',
      'cronExpression',
    ]);
    expect(errors[0]?.messageKey).toBe(`${JOB_FORM_MESSAGE_NS}.required`);
  });

  it('Cron 语法与长度不合法', () => {
    const model = jobFormFromRecord(
      customJob({ cron: '0 0 9 * *', executor: 'demoJobClean' }),
    );
    model.executorName = 'demoJobClean';
    model.jobName = '任务A';
    expect(validateJobForm(model, openExecutors)).toEqual([
      {
        field: 'cronExpression',
        messageKey: expect.stringContaining('invalidCron'),
      },
    ]);

    model.cronExpression = `${'0 '.repeat(JOB_FORM_LIMITS.cronMax)}`;
    expect(
      validateJobForm(model, openExecutors).some(
        (item) => item.field === 'cronExpression',
      ),
    ).toBe(true);
  });

  it('接受合法 Quartz cron 与固定间隔边界值', () => {
    const model = jobFormFromRecord(
      customJob({ cron: '*/10 0-30 9,18 ? * MON-FRI 2026' }),
    );
    model.executorName = 'demoJobClean';
    model.jobName = '任务A';
    expect(validateJobForm(model, openExecutors)).toEqual([]);

    clearJobTriggerFields(model, 'interval');
    model.intervalSeconds = JOB_FORM_LIMITS.intervalMin;
    expect(validateJobForm(model, openExecutors)).toEqual([]);
    model.intervalSeconds = JOB_FORM_LIMITS.intervalMax;
    expect(validateJobForm(model, openExecutors)).toEqual([]);
  });

  it('固定间隔超范围报错，非整数拒绝', () => {
    const model = createEmptyJobForm();
    model.jobName = '任务B';
    model.executorName = 'demoJobClean';
    clearJobTriggerFields(model, 'interval');

    model.intervalSeconds = JOB_FORM_LIMITS.intervalMin - 1;
    expect(
      validateJobForm(model, openExecutors).find(
        (item) => item.field === 'intervalSeconds',
      )?.messageKey,
    ).toContain('intervalRange');

    model.intervalSeconds = JOB_FORM_LIMITS.intervalMax + 1;
    expect(
      validateJobForm(model, openExecutors).some(
        (item) => item.field === 'intervalSeconds',
      ),
    ).toBe(true);

    model.intervalSeconds = 10.5;
    expect(
      validateJobForm(model, openExecutors).some(
        (item) => item.field === 'intervalSeconds',
      ),
    ).toBe(true);
  });

  it('执行器声明参数必填时拒绝空参数，并限制参数长度', () => {
    const model = createEmptyJobForm();
    model.jobName = '任务C';
    model.executorName = 'docRecycleCleanup';
    model.cronExpression = '0 0 4 * * ?';

    expect(
      validateJobForm(model, openExecutors).find(
        (item) => item.field === 'jobParams',
      ),
    ).toBeDefined();

    model.jobParams = '{"days":7}';
    expect(validateJobForm(model, openExecutors)).toEqual([]);

    model.jobParams = 'x'.repeat(JOB_FORM_LIMITS.paramsMax + 1);
    expect(
      validateJobForm(model, openExecutors).find(
        (item) => item.field === 'jobParams',
      )?.messageKey,
    ).toContain('paramsTooLong');
  });

  it('重试次数与重试间隔越界报错，描述超长报错', () => {
    const model = createEmptyJobForm();
    model.jobName = '任务D';
    model.executorName = 'demoJobClean';
    model.cronExpression = '0 0 4 * * ?';

    model.maxRetryTimes = JOB_FORM_LIMITS.retryTimesMax + 1;
    model.retryInterval = JOB_FORM_LIMITS.retryIntervalMax + 1;
    model.description = 'x'.repeat(JOB_FORM_LIMITS.descriptionMax + 1);
    const fields = validateJobForm(model, openExecutors).map(
      (item) => item.field,
    );
    expect(fields).toEqual(
      expect.arrayContaining(['maxRetryTimes', 'retryInterval', 'description']),
    );

    model.maxRetryTimes = JOB_FORM_LIMITS.retryTimesMax;
    model.retryInterval = JOB_FORM_LIMITS.retryIntervalMin;
    model.description = '';
    expect(validateJobForm(model, openExecutors)).toEqual([]);
  });

  it('执行器不在开放目录时报错', () => {
    const model = createEmptyJobForm();
    model.jobName = '任务E';
    model.executorName = 'notOpenExecutor';
    model.cronExpression = '0 0 4 * * ?';
    expect(
      validateJobForm(model, openExecutors).map((item) => item.field),
    ).toContain('executorName');
  });

  it('按执行器 paramsSchema 校验参数类型/必填/枚举/额外属性', () => {
    const model = createEmptyJobForm();
    model.jobName = '任务F';
    model.executorName = 'docRecycleCleanup';
    model.cronExpression = '0 0 4 * * ?';

    model.jobParams = '{"days":0,"mode":"turbo","extra":1}';
    const error = validateJobForm(model, openExecutors).find(
      (item) => item.field === 'jobParams',
    );
    expect(error?.messageKey).toBe(
      `${JOB_FORM_MESSAGE_NS}.paramsSchemaInvalid`,
    );
    const detail = String(error?.params?.detail);
    expect(detail).toContain('$.days 不能小于 1');
    expect(detail).toContain('$.mode 只允许取值为 fast / slow');
    expect(detail).toContain('$.extra 不允许的参数键：extra');

    model.jobParams = '{"days":"7"}';
    expect(
      validateJobForm(model, openExecutors).find(
        (item) => item.field === 'jobParams',
      )?.messageKey,
    ).toBe(`${JOB_FORM_MESSAGE_NS}.paramsSchemaInvalid`);

    model.jobParams = '{"days":7,"mode":"fast"}';
    expect(validateJobForm(model, openExecutors)).toEqual([]);
  });

  it('参数契约校验独立函数：非对象/缺必填/非法 JSON 均报错', () => {
    expect(validateJobParamsSchema(retentionSchema, '[1]')).toEqual([
      { message: '执行参数必须是 JSON 对象', path: '$' },
    ]);
    expect(validateJobParamsSchema(retentionSchema, '{ 坏 ')).toEqual([
      { message: '执行参数必须是 JSON 对象', path: '$' },
    ]);
    expect(validateJobParamsSchema(retentionSchema, '{}')).toEqual([
      { message: '缺少必填参数：days', path: '$.days' },
    ]);
    expect(validateJobParamsSchema(retentionSchema, '{"days":2}')).toEqual([]);
    expect(validateJobParamsSchema('{ bad', '{}')[0]?.message).toContain(
      '不是合法 JSON',
    );
  });
});

describe('必填文案占位符', () => {
  const labels: Record<string, string> = {
    [`${JOB_FORM_MESSAGE_NS}.cronExpression`]: 'Cron 表达式',
    [`${JOB_FORM_MESSAGE_NS}.executorName`]: '执行器',
    [`${JOB_FORM_MESSAGE_NS}.intervalSeconds`]: '间隔秒数',
    [`${JOB_FORM_MESSAGE_NS}.jobName`]: '任务名称',
    [`${JOB_FORM_MESSAGE_NS}.jobParams`]: '执行参数',
  };
  const translate = (key: string) => labels[key] ?? key;

  it('把 {field} 替换为对应字段标签', () => {
    expect(fillJobFormErrorField('{field}不能为空', 'jobName', translate)).toBe(
      '任务名称不能为空',
    );
    expect(
      fillJobFormErrorField('{field}不能为空', 'executorName', translate),
    ).toBe('执行器不能为空');
    expect(
      fillJobFormErrorField('{field}不能为空', 'intervalSeconds', translate),
    ).toBe('间隔秒数不能为空');
    expect(
      fillJobFormErrorField('{field}不能为空', 'cronExpression', translate),
    ).toBe('Cron 表达式不能为空');
    expect(
      fillJobFormErrorField('{field}不能为空', 'jobParams', translate),
    ).toBe('执行参数不能为空');
  });

  it('未知字段或不含占位符时原样返回', () => {
    expect(fillJobFormErrorField('{field}不能为空', 'unknown', translate)).toBe(
      '{field}不能为空',
    );
    expect(
      fillJobFormErrorField('Cron 表达式非法', 'cronExpression', translate),
    ).toBe('Cron 表达式非法');
  });
});

describe('服务端错误消息映射', () => {
  it('按关键词映射到字段', () => {
    expect(matchJobFormErrorField('任务名称已存在：日志清理')).toBe('jobName');
    expect(
      matchJobFormErrorField('执行器 docRecycleCleanup 要求填写执行参数'),
    ).toBe('jobParams');
    expect(matchJobFormErrorField('执行器不存在或未开放自定义调度：x')).toBe(
      'executorName',
    );
    expect(matchJobFormErrorField('Cron 表达式非法：0 0 9 * *')).toBe(
      'cronExpression',
    );
    expect(matchJobFormErrorField('固定间隔必须在 10~2592000 秒之间')).toBe(
      'intervalSeconds',
    );
    expect(matchJobFormErrorField('未知失败原因')).toBeNull();
  });
});
