import { describe, expect, it } from 'vitest';

import { isValidQuartzCron } from '../cron';

describe('共享 Quartz cron 校验', () => {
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
    expect(isValidQuartzCron()).toBe(false);
    expect(isValidQuartzCron('')).toBe(false);
  });
});
