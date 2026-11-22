import type { SearchField } from '../src/search-form.types';

import dayjs from 'dayjs';
import { afterAll, beforeAll, describe, expect, it, vi } from 'vitest';

import {
  buildSearchValues,
  createSearchModel,
  resetSearchModel,
  syncSearchModel,
} from '../src/search-form.utils';

// 固定测试时区，避免断言随运行机器变化
beforeAll(() => vi.stubEnv('TZ', 'Asia/Shanghai'));
afterAll(() => vi.unstubAllEnvs());

const fields: SearchField[] = [
  { label: '任务名称', name: 'jobName' },
  {
    label: '执行状态',
    name: 'status',
    type: 'select',
    defaultValue: '0',
  },
  {
    label: '开始时间',
    name: 'startTime',
    type: 'dateRange',
    transform: 'dayRange',
  },
];

describe('search-form.utils', () => {
  it('createSearchModel 按字段声明生成初始模型', () => {
    expect(createSearchModel(fields)).toEqual({
      jobName: undefined,
      status: '0',
      startTime: undefined,
    });
  });

  it('syncSearchModel 移除已删除字段并补齐新增字段', () => {
    const model: Record<string, any> = {
      jobName: 'demo',
      removed: 1,
    };
    syncSearchModel(model, fields);
    expect(model).toEqual({
      jobName: 'demo',
      status: '0',
      startTime: undefined,
    });
    expect('removed' in model).toBe(false);
  });

  it('buildSearchValues 返回浅拷贝且不改动原模型', () => {
    const model: Record<string, any> = { jobName: 'demo' };
    const values = buildSearchValues(
      [{ label: '任务名称', name: 'jobName' }],
      model,
    );
    expect(values).toEqual({ jobName: 'demo' });
    expect(values).not.toBe(model);
  });

  it('buildSearchValues 将日期范围转为 params 并删除原字段', () => {
    const model: Record<string, any> = {
      jobName: 'demo',
      startTime: [dayjs('2026-11-19'), dayjs('2026-11-19')],
    };
    const values = buildSearchValues(fields, model);
    expect(values.jobName).toBe('demo');
    expect('startTime' in values).toBe(false);
    expect(values.params).toEqual({
      beginTime: '2026-11-18T16:00:00.000Z',
      endTime: '2026-11-19T16:00:00.000Z',
    });
  });

  it('buildSearchValues 日期范围为空时不写入 params', () => {
    const values = buildSearchValues(fields, { jobName: 'demo' });
    expect('params' in values).toBe(false);
  });

  it('resetSearchModel 恢复字段默认值', () => {
    const model: Record<string, any> = {
      jobName: 'demo',
      status: '1',
      startTime: [dayjs(), dayjs()],
    };
    resetSearchModel(model, fields);
    expect(model).toEqual({
      jobName: undefined,
      status: '0',
      startTime: undefined,
    });
  });
});
