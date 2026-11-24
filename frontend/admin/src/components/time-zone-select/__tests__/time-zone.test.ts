import { describe, expect, it } from 'vitest';

import {
  getRuntimeTimeZone,
  getTimeZoneLabel,
  getTimeZoneOffset,
  getTimeZoneOptions,
  listTimeZones,
} from '../src/time-zone';

describe('time-zone 工具', () => {
  it('恒定时区偏移按 UTC±HH:mm 归一', () => {
    // Asia/Shanghai 无夏令时，偏移全年恒定，可用于稳定断言
    expect(getTimeZoneOffset('Asia/Shanghai')).toBe('UTC+08:00');
    expect(getTimeZoneOffset('UTC')).toBe('UTC+00:00');
  });

  it('非法时区返回空偏移且不影响文案', () => {
    expect(getTimeZoneOffset('Not/AZone')).toBe('');
    expect(getTimeZoneLabel('Not/AZone')).toBe('Not/AZone');
  });

  it('常用时区文案拼接中文简名与偏移', () => {
    expect(getTimeZoneLabel('Asia/Shanghai')).toBe(
      '上海 · Asia/Shanghai（UTC+08:00）',
    );
  });

  it('时区清单含 UTC 与运行时时区，且保持升序', () => {
    const zones = listTimeZones();
    expect(zones).toContain('UTC');
    expect(zones).toContain(getRuntimeTimeZone());
    expect([...zones].sort((left, right) => left.localeCompare(right))).toEqual(
      zones,
    );
  });

  it('下拉选项与清单一一对应且值唯一', () => {
    const options = getTimeZoneOptions();
    const zones = listTimeZones();
    expect(options).toHaveLength(zones.length);
    expect(new Set(options.map((item) => item.value)).size).toBe(
      options.length,
    );
    expect(options.map((item) => item.value)).toEqual(zones);
  });
});
