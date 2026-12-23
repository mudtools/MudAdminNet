import { describe, expect, it } from 'vitest';

import {
  CONTEXT_USAGE_CATEGORY_ORDER,
  formatCompactTokens,
  resolveContextUsageSegments,
} from '../context-usage';

describe('context-usage 纯函数', () => {
  it('formatCompactTokens 按千/百万紧凑格式化并去尾零', () => {
    expect(formatCompactTokens(0)).toBe('0');
    expect(formatCompactTokens(-10)).toBe('0');
    expect(formatCompactTokens(Number.NaN)).toBe('0');
    expect(formatCompactTokens(463)).toBe('463');
    expect(formatCompactTokens(1000)).toBe('1K');
    expect(formatCompactTokens(4150)).toBe('4.15K');
    expect(formatCompactTokens(69300)).toBe('69.3K');
    expect(formatCompactTokens(300_000)).toBe('300K');
    expect(formatCompactTokens(1_250_000)).toBe('1.25M');
  });

  it('resolveContextUsageSegments 过滤未知与零值、合并重复并按固定顺序输出', () => {
    const segments = resolveContextUsageSegments(
      [
        { key: 'unknown', tokens: 5000 },
        { key: 'messages', tokens: 30_000 },
        { key: 'systemPrompt', tokens: 0 },
        { key: 'tools', tokens: 4000 },
        { key: 'tools', tokens: 150 },
      ],
      100_000,
    );

    expect(segments.map((item) => item.key)).toEqual(['tools', 'messages']);
    expect(segments.map((item) => item.tokens)).toEqual([4150, 30_000]);
    expect(segments[0]?.percent).toBeCloseTo(4.15);
  });

  it('分类总和超出预算时按总和归一宽度避免溢出，空数据返回空数组', () => {
    const segments = resolveContextUsageSegments(
      [
        { key: 'messages', tokens: 60_000 },
        { key: 'systemPrompt', tokens: 40_000 },
      ],
      50_000,
    );

    expect(CONTEXT_USAGE_CATEGORY_ORDER[0]).toBe('systemPrompt');
    expect(segments.map((item) => item.percent)).toEqual([40, 60]);
    expect(resolveContextUsageSegments(null)).toEqual([]);
    expect(resolveContextUsageSegments([])).toEqual([]);
  });
});
