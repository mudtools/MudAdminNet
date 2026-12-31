import type {
  AiAutoTask,
  AiAutoTaskLimits,
  AiAutoTaskOptions,
} from '@mud/contracts/ai';

import type { AutoTaskTranslator } from '../auto-task';
import type { AutoTaskFormModel } from '../auto-task-form';

import { describe, expect, it } from 'vitest';

import {
  autoTaskStatusColor,
  autoTaskStatusLabel,
  deriveAutoTaskStatus,
  formatSchedule,
  AUTO_TASK_MESSAGE_NS as NS,
  weekdayLabel,
} from '../auto-task';
import { autoTaskErrorMessage, mapAutoTaskError } from '../auto-task-errors';
import {
  autoTaskFormFromRecord,
  buildAutoTaskSchedule,
  buildAutoTaskSummary,
  createEmptyAutoTaskForm,
  toAutoTaskBo,
} from '../auto-task-form';
import { validateAutoTaskForm } from '../auto-task-validation';

const t: AutoTaskTranslator = (key, params) =>
  params ? `${key}|${JSON.stringify(params)}` : key;

const limits: AiAutoTaskLimits = {
  descriptionMaxChars: 200,
  jobNameMaxChars: 64,
  maxRecipientUserIds: 50,
  maxTurnsDefault: 10,
  maxTurnsMax: 50,
  maxTurnsMin: 1,
  maxWriteToolWhitelist: 10,
  taskPromptMaxChars: 2000,
  timeoutSecondsDefault: 600,
  timeoutSecondsMax: 3600,
  timeoutSecondsMin: 10,
};

function options(
  overrides: Partial<AiAutoTaskOptions> = {},
): AiAutoTaskOptions {
  return {
    agents: [{ id: '1001', name: '巡检助手' }],
    automationEnabled: true,
    currentUser: { id: '9001', name: '张三' },
    limits,
    writeTools: [
      {
        description: '创建通知',
        displayName: '发送通知',
        name: 'notify',
        toolKey: 'notify.send',
      },
    ],
    ...overrides,
  };
}

function form(overrides: Partial<AutoTaskFormModel> = {}): AutoTaskFormModel {
  return {
    ...createEmptyAutoTaskForm('9001'),
    agentId: '1001',
    taskPrompt: '汇总昨日新增告警并生成日报',
    ...overrides,
  };
}

const record: AiAutoTask = {
  agentAvailable: true,
  agentId: '1001',
  agentName: '巡检助手',
  budgetTokens: 0,
  cronExpression: '0 30 8 ? * TUE',
  jobId: '5001',
  jobName: '每日告警日报',
  lastRun: null,
  manageable: true,
  maxTurns: 8,
  ownerUserId: '9001',
  paused: false,
  recipientUserIds: ['9001', '9002'],
  retryOnFailure: true,
  runIdentity: 'creator',
  schedule: { kind: 'weekly', time: '08:30', weekDay: 2 },
  scheduled: true,
  syncState: 'synced',
  taskPrompt: '汇总昨日新增告警',
  timeoutSeconds: 300,
  triggerType: 'cron',
  writeToolWhitelist: ['notify.send'],
};

describe('综合状态派生', () => {
  it('执行器未开放优先于其它状态', () => {
    expect(
      deriveAutoTaskStatus({
        paused: true,
        syncState: 'executorMissing',
        triggerType: 'manual',
      }),
    ).toBe('executorMissing');
  });

  it('暂停优先于仅手动与待收敛', () => {
    expect(
      deriveAutoTaskStatus({
        paused: true,
        syncState: 'pending',
        triggerType: 'manual',
      }),
    ).toBe('paused');
  });

  it('仅手动在未暂停时显示仅手动', () => {
    expect(
      deriveAutoTaskStatus({
        paused: false,
        syncState: 'synced',
        triggerType: 'manual',
      }),
    ).toBe('manual');
  });

  it('待收敛在已启用前判定，其余归为已启用', () => {
    expect(
      deriveAutoTaskStatus({
        paused: false,
        syncState: 'pending',
        triggerType: 'cron',
      }),
    ).toBe('pending');
    expect(
      deriveAutoTaskStatus({
        paused: false,
        syncState: 'synced',
        triggerType: 'cron',
      }),
    ).toBe('enabled');
  });

  it('状态文案与语义色齐全', () => {
    expect(autoTaskStatusLabel('paused', t)).toBe(`${NS}.status.paused`);
    expect(autoTaskStatusColor('enabled')).toBe('success');
    expect(autoTaskStatusColor('executorMissing')).toBe('error');
  });
});

describe('执行计划人话格式化', () => {
  it('每天/每周/每月/自定义/仅手动各类型', () => {
    expect(formatSchedule({ kind: 'daily', time: '09:00' }, t)).toContain(
      `${NS}.schedule.daily`,
    );
    expect(
      formatSchedule({ kind: 'weekly', time: '08:30', weekDay: 2 }, t),
    ).toContain(`${NS}.weekday.2`);
    expect(
      formatSchedule({ kind: 'monthly', dayOfMonth: 15, time: '10:00' }, t),
    ).toContain('"day":15');
    expect(
      formatSchedule({ customCron: '0 0 9 ? * MON', kind: 'custom' }, t),
    ).toContain('0 0 9 ? * MON');
    expect(formatSchedule({ kind: 'manual' }, t)).toBe(`${NS}.schedule.manual`);
  });

  it('空计划返回空串，星期越界回退周一', () => {
    expect(formatSchedule(null, t)).toBe('');
    expect(weekdayLabel(9, t)).toBe(`${NS}.weekday.1`);
  });
});

describe('表单模型与请求体转换', () => {
  it('新建默认值为每天 09:00、创建者身份、默认推送给当前用户', () => {
    expect(createEmptyAutoTaskForm('9001')).toMatchObject({
      agentId: '',
      recipientUserIds: ['9001'],
      runIdentity: 'creator',
      scheduleKind: 'daily',
      time: '09:00',
    });
    expect(createEmptyAutoTaskForm().recipientUserIds).toEqual([]);
  });

  it('编辑回填直接取结构化 DTO', () => {
    const model = autoTaskFormFromRecord(record);
    expect(model).toMatchObject({
      agentId: '1001',
      jobId: '5001',
      jobName: '每日告警日报',
      recipientUserIds: ['9001', '9002'],
      scheduleKind: 'weekly',
      time: '08:30',
      weekDay: 2,
      writeToolWhitelist: ['notify.send'],
    });
    // 自定义计划缺失时用列表 Cron 兜底
    const custom = autoTaskFormFromRecord({
      ...record,
      schedule: { kind: 'custom' },
    });
    expect(custom.customCron).toBe('0 30 8 ? * TUE');
  });

  it('计划结构只携带当前类型字段', () => {
    const model = form({ scheduleKind: 'monthly', dayOfMonth: 5 });
    expect(buildAutoTaskSchedule(model)).toEqual({
      dayOfMonth: 5,
      kind: 'monthly',
      time: '09:00',
    });
    expect(buildAutoTaskSchedule(form({ scheduleKind: 'manual' }))).toEqual({
      kind: 'manual',
    });
    expect(
      buildAutoTaskSchedule(
        form({ customCron: ' 0 0 9 ? * MON ', scheduleKind: 'custom' }),
      ),
    ).toEqual({ customCron: '0 0 9 ? * MON', kind: 'custom' });
  });

  it('请求体裁剪文本、空串转 null、system 身份清空写白名单', () => {
    const payload = toAutoTaskBo(
      form({
        description: '  ',
        jobName: ' 每日日报 ',
        maxTurns: 5,
        recipientUserIds: ['9001'],
        runIdentity: 'system',
        taskPrompt: ' 汇总告警 ',
        writeToolWhitelist: ['notify.send'],
      }),
      false,
    );
    expect(payload).toMatchObject({
      agentId: '1001',
      description: null,
      jobName: '每日日报',
      maxTurns: 5,
      paused: false,
      recipientUserIds: ['9001'],
      runIdentity: 'system',
      taskPrompt: '汇总告警',
      writeToolWhitelist: [],
    });
    expect(typeof payload.agentId).toBe('string');
    expect(
      (payload.recipientUserIds ?? []).every((id) => typeof id === 'string'),
    ).toBe(true);
    expect(toAutoTaskBo(form({ agentId: '' }), true)).toMatchObject({
      agentId: null,
      paused: true,
    });
  });
});

describe('表单校验', () => {
  it('合法表单无错误', () => {
    expect(
      validateAutoTaskForm(form({ jobName: '每日日报' }), options()),
    ).toEqual([]);
  });

  it('必填项缺失给出字段与文案 key', () => {
    const errors = validateAutoTaskForm(
      form({ agentId: '', jobName: ' ', taskPrompt: '' }),
      options(),
    );
    expect(errors).toEqual(
      expect.arrayContaining([
        expect.objectContaining({
          field: 'jobName',
          messageKey: `${NS}.validate.jobNameRequired`,
        }),
        expect.objectContaining({
          field: 'agentId',
          messageKey: `${NS}.validate.agentRequired`,
        }),
        expect.objectContaining({
          field: 'taskPrompt',
          messageKey: `${NS}.validate.promptRequired`,
        }),
      ]),
    );
  });

  it('长度与候选智能体校验', () => {
    const errors = validateAutoTaskForm(
      form({
        agentId: '404',
        jobName: 'a'.repeat(65),
        taskPrompt: 'b'.repeat(2001),
      }),
      options(),
    );
    expect(errors).toEqual(
      expect.arrayContaining([
        expect.objectContaining({ field: 'jobName' }),
        expect.objectContaining({
          field: 'agentId',
          messageKey: `${NS}.validate.agentUnavailable`,
        }),
        expect.objectContaining({ field: 'taskPrompt' }),
      ]),
    );
  });

  it.each([
    ['daily', { time: '24:00' }, `${NS}.validate.timeInvalid`],
    ['weekly', { time: '09:00', weekDay: 8 }, `${NS}.validate.weekdayInvalid`],
    [
      'monthly',
      { dayOfMonth: 0, time: '09:00' },
      `${NS}.validate.monthInvalid`,
    ],
    ['custom', { customCron: '' }, `${NS}.validate.cronRequired`],
    ['custom', { customCron: 'not a cron' }, `${NS}.validate.cronInvalid`],
  ])('执行计划 %s 非法输入给出错误', (scheduleKind, patch, key) => {
    const errors = validateAutoTaskForm(
      form({
        jobName: '日报',
        scheduleKind: scheduleKind as AutoTaskFormModel['scheduleKind'],
        ...patch,
      }),
      options(),
    );
    expect(errors).toEqual([
      expect.objectContaining({ field: 'schedule', messageKey: key }),
    ]);
  });

  it('合法自定义 Cron 与仅手动通过', () => {
    expect(
      validateAutoTaskForm(
        form({
          jobName: '日报',
          customCron: '0 0 9 ? * MON-FRI',
          scheduleKind: 'custom',
        }),
        options(),
      ),
    ).toEqual([]);
    expect(
      validateAutoTaskForm(
        form({ jobName: '日报', scheduleKind: 'manual' }),
        options(),
      ),
    ).toEqual([]);
  });

  it('数值区间、白名单与接收人上限校验', () => {
    const errors = validateAutoTaskForm(
      form({
        budgetTokens: -1,
        description: 'd'.repeat(201),
        jobName: '日报',
        maxTurns: 51,
        recipientUserIds: ['1'],
        timeoutSeconds: 9,
        writeToolWhitelist: ['notify.send'],
      }),
      options({ limits: { ...limits, maxRecipientUserIds: 0 } }),
    );
    expect(errors.map((error) => error.field)).toEqual(
      expect.arrayContaining([
        'maxTurns',
        'timeoutSeconds',
        'budgetTokens',
        'recipientUserIds',
        'description',
      ]),
    );
  });

  it('system 身份禁止带写工具白名单', () => {
    const errors = validateAutoTaskForm(
      form({
        jobName: '日报',
        runIdentity: 'system',
        writeToolWhitelist: ['notify.send'],
      }),
      options(),
    );
    expect(errors).toEqual([
      expect.objectContaining({
        field: 'writeToolWhitelist',
        messageKey: `${NS}.validate.systemWhitelistForbidden`,
      }),
    ]);
  });

  it('写工具白名单数量上限', () => {
    const errors = validateAutoTaskForm(
      form({ jobName: '日报', writeToolWhitelist: ['a', 'b'] }),
      options({ limits: { ...limits, maxWriteToolWhitelist: 1 } }),
    );
    expect(errors).toEqual([
      expect.objectContaining({ field: 'writeToolWhitelist' }),
    ]);
  });
});

describe('摘要句与错误映射', () => {
  it('摘要句包含计划、智能体、截断指令与接收人', () => {
    const text = buildAutoTaskSummary(
      {
        agentName: '巡检助手',
        prompt: '汇总昨日新增告警并生成日报，并推送给值班组',
        recipientNames: ['张三', '李四'],
        scheduleText: '每天 09:00',
      },
      t,
    );
    expect(text).toContain(`${NS}.summary.template`);
    expect(text).toContain('巡检助手');
    expect(text).toContain('…');
    expect(text).toContain('张三');
    expect(text).toContain('李四');
    expect(text).toContain(`${NS}.summary.separator`);
  });

  it('摘要句在指令/智能体/接收人缺失时使用兜底文案', () => {
    const text = buildAutoTaskSummary(
      {
        agentName: '',
        prompt: '  ',
        recipientNames: [],
        scheduleText: '仅手动',
      },
      t,
    );
    expect(text).toContain(`${NS}.summary.emptyPrompt`);
    expect(text).toContain(`${NS}.summary.emptyAgent`);
    expect(text).toContain(`${NS}.summary.creatorFallback`);
  });

  it('后端错误映射到字段与友好文案', () => {
    expect(mapAutoTaskError('任务名称已存在：每日告警日报')).toEqual({
      field: 'jobName',
      messageKey: `${NS}.errors.nameExists`,
    });
    expect(mapAutoTaskError('自动运行总开关未开启')).toEqual({
      field: null,
      messageKey: `${NS}.errors.automationDisabled`,
    });
    expect(mapAutoTaskError('Cron 表达式非法')).toEqual({
      field: 'schedule',
      messageKey: `${NS}.errors.cronInvalid`,
    });
    expect(mapAutoTaskError('未知网络错误')).toEqual({
      field: null,
      messageKey: null,
    });
  });

  it('未知异常提取 Error.message，否则回退默认提示', () => {
    expect(autoTaskErrorMessage(new Error('boom'), 'fallback')).toBe('boom');
    expect(autoTaskErrorMessage('plain', 'fallback')).toBe('fallback');
  });
});
