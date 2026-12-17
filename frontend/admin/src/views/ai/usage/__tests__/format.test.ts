import { describe, expect, it } from 'vitest';

import {
  durationDisplay,
  formatCompactNumber,
  formatDurationMs,
  formatExactNumber,
} from '../format';

describe('用量看板数值格式化', () => {
  it('Token 按 K/M/B 自动换算', () => {
    expect(formatCompactNumber(0)).toBe('0');
    expect(formatCompactNumber(702)).toBe('702');
    expect(formatCompactNumber(3007)).toBe('3.01K');
    expect(formatCompactNumber(702_595)).toBe('702.6K');
    expect(formatCompactNumber(3_306_499)).toBe('3.31M');
    expect(formatCompactNumber(1_000_000_000)).toBe('1B');
  });

  it('精确值使用千分位供悬浮提示', () => {
    expect(formatExactNumber(3_306_499)).toBe('3,306,499');
  });

  it('耗时按 ms / s / min 自动换算并去掉多余小数', () => {
    expect(durationDisplay(0)).toEqual({
      decimals: 0,
      suffix: ' ms',
      value: 0,
    });
    expect(durationDisplay(222)).toEqual({
      decimals: 0,
      suffix: ' ms',
      value: 222,
    });
    expect(durationDisplay(6761)).toEqual({
      decimals: 1,
      suffix: ' s',
      value: 6.761,
    });
    expect(durationDisplay(120_000)).toEqual({
      decimals: 1,
      suffix: ' min',
      value: 2,
    });
    expect(formatDurationMs(999)).toBe('999 ms');
    expect(formatDurationMs(6761)).toBe('6.8 s');
    expect(formatDurationMs(29_000)).toBe('29 s');
    expect(formatDurationMs(120_000)).toBe('2 min');
  });
});
