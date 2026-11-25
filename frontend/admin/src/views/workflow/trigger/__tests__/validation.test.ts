import { describe, expect, it } from 'vitest';

import {
  isValidEventKey,
  isValidQuartzCron,
  normalizeInputMapping,
} from '../validation';

describe('触发器本地校验', () => {
  it('接受常用 Quartz cron 并拒绝段数、范围与占位符错误', () => {
    expect(isValidQuartzCron('0 0 9 * * ?')).toBe(true);
    expect(isValidQuartzCron('*/10 0-30 9,18 ? * MON-FRI 2026')).toBe(true);
    expect(isValidQuartzCron('0 0 0 L * ?')).toBe(true);
    expect(isValidQuartzCron('0 0 0 ? * 6#5')).toBe(true);

    expect(isValidQuartzCron('0 0 9 * *')).toBe(false);
    expect(isValidQuartzCron('60 0 9 * * ?')).toBe(false);
    expect(isValidQuartzCron('0 0 9 * * *')).toBe(false);
    expect(isValidQuartzCron('0 0 9 ? * ?')).toBe(false);
    expect(isValidQuartzCron('*/0 0 9 * * ?')).toBe(false);
    expect(isValidQuartzCron('0 0 9 * * 6#6')).toBe(false);
  });

  it('事件名限制长度与非法字符', () => {
    expect(isValidEventKey('workflow.task.created')).toBe(true);
    expect(isValidEventKey('order:created')).toBe(true);
    expect(isValidEventKey('')).toBe(false);
    expect(isValidEventKey('事件名')).toBe(false);
    expect(isValidEventKey(`a${'x'.repeat(200)}`)).toBe(false);
  });

  it('入参映射只接受字符串值组成的 JSON 对象', () => {
    expect(normalizeInputMapping('')).toBe('');
    expect(
      normalizeInputMapping('{"days":"{{payload.days}}","title":"固定标题"}'),
    ).toBe('{"days":"{{payload.days}}","title":"固定标题"}');
    expect(normalizeInputMapping('[]')).toBeNull();
    expect(normalizeInputMapping('{bad')).toBeNull();
    expect(normalizeInputMapping('{"days":3}')).toBeNull();
    expect(normalizeInputMapping('{"days":null}')).toBeNull();
  });
});
