import { describe, expect, it } from 'vitest';

import {
  durationDisplay,
  formatCompactNumber,
  formatDurationMs,
  formatExactNumber,
  formatRatePercent,
  usageRate,
  usageSceneColor,
  usageSceneLabelKey,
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

describe('用量场景与成功率', () => {
  it('场景标签键：已知场景返回文案键，未知或空返回 undefined', () => {
    expect(usageSceneLabelKey('chat')).toBe('pages.ai.usage.scenes.chat');
    expect(usageSceneLabelKey('index')).toBe('pages.ai.usage.scenes.index');
    expect(usageSceneLabelKey('memory')).toBe('pages.ai.usage.scenes.memory');
    expect(usageSceneLabelKey('retrieval')).toBe(
      'pages.ai.usage.scenes.retrieval',
    );
    expect(usageSceneLabelKey('unknown')).toBeUndefined();
    expect(usageSceneLabelKey(null)).toBeUndefined();
    expect(usageSceneLabelKey(undefined)).toBeUndefined();
  });

  it('场景配色：已知场景取色，未知或空回退 default', () => {
    expect(usageSceneColor('chat')).toBe('blue');
    expect(usageSceneColor('index')).toBe('orange');
    expect(usageSceneColor('memory')).toBe('purple');
    expect(usageSceneColor('retrieval')).toBe('cyan');
    expect(usageSceneColor('whatever')).toBe('default');
    expect(usageSceneColor(null)).toBe('default');
    expect(usageSceneColor(undefined)).toBe('default');
  });

  it('成功率：零调用按 0，其余按 (调用-失败)/调用', () => {
    expect(usageRate(0, 0)).toBe(0);
    expect(usageRate(10, 0)).toBe(1);
    expect(usageRate(10, 2)).toBe(0.8);
    expect(usageRate(3, 3)).toBe(0);
  });

  it('比例转百分比：保留一位小数', () => {
    expect(formatRatePercent(0)).toBe('0.0%');
    expect(formatRatePercent(1)).toBe('100.0%');
    expect(formatRatePercent(0.8)).toBe('80.0%');
    expect(formatRatePercent(0.33333)).toBe('33.3%');
  });
});
