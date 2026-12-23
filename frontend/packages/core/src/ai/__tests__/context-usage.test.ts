import { describe, expect, it } from 'vitest';

import {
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

  it('按固定 6 分类顺序排序，超预算按总和归一宽度避免溢出，空数据返回空数组', () => {
    const segments = resolveContextUsageSegments(
      [
        { key: 'messages', tokens: 30_000 },
        { key: 'skills', tokens: 5_000 },
        { key: 'mcp', tokens: 5_000 },
        { key: 'tools', tokens: 10_000 },
        { key: 'knowledge', tokens: 5_000 },
        { key: 'systemPrompt', tokens: 5_000 },
      ],
      50_000,
    );

    expect(segments.map((item) => item.key)).toEqual([
      'systemPrompt',
      'knowledge',
      'tools',
      'mcp',
      'skills',
      'messages',
    ]);
    expect(segments[0]?.percent).toBe(8.33);
    expect(segments[2]?.percent).toBe(16.67);
    expect(segments[5]?.percent).toBe(50);
    expect(resolveContextUsageSegments(null)).toEqual([]);
    expect(resolveContextUsageSegments([])).toEqual([]);
  });
});
