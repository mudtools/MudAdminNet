import { describe, expect, it } from 'vitest';

import {
  buildHighlightSegments,
  buildTextRangeSegments,
  clampRange,
} from '../highlight-segments.js';

describe('clampRange', () => {
  it('完全越界的区间被裁剪到有效范围内', () => {
    expect(clampRange(-10, 5, 8)).toEqual({ end: 5, start: 0 });
    expect(clampRange(3, 99, 8)).toEqual({ end: 8, start: 3 });
    expect(clampRange(5, 5, 8)).toEqual({ end: 5, start: 5 });
  });

  it('end 小于 start 时收敛为不产生负长度', () => {
    expect(clampRange(6, 2, 8)).toEqual({ end: 6, start: 6 });
  });

  it('空文本时任何区间都收敛为 0', () => {
    expect(clampRange(0, 10, 0)).toEqual({ end: 0, start: 0 });
  });
});

describe('buildHighlightSegments（后端命中区间版）', () => {
  it('无区间时整段非命中，空文本返回空数组', () => {
    expect(buildHighlightSegments('正文', [])).toEqual([
      { highlight: false, text: '正文' },
    ]);
    expect(buildHighlightSegments('正文', null)).toEqual([
      { highlight: false, text: '正文' },
    ]);
    expect(buildHighlightSegments('', [{ end: 2, start: 0 }])).toEqual([]);
  });

  it('按区间切分并保留区间外原文', () => {
    const segments = buildHighlightSegments('报销需要发票和审批单', [
      { end: 5, start: 2 },
    ]);

    expect(segments).toEqual([
      { highlight: false, text: '报销' },
      { highlight: true, text: '需要发' },
      { highlight: false, text: '票和审批单' },
    ]);
  });

  it('排序并合并重叠/乱序区间，不重复渲染', () => {
    const segments = buildHighlightSegments('abcdef', [
      { end: 4, start: 2 },
      { end: 3, start: 1 },
    ]);

    expect(segments).toEqual([
      { highlight: false, text: 'a' },
      { highlight: true, text: 'bcd' },
      { highlight: false, text: 'ef' },
    ]);
  });

  it('越界区间收敛到文本范围，零长区间忽略', () => {
    const segments = buildHighlightSegments('abc', [
      { end: 99, start: -5 },
      { end: 1, start: 1 },
    ]);

    expect(segments).toEqual([{ highlight: true, text: 'abc' }]);
  });
});

describe('buildTextRangeSegments（全文绝对区间版）', () => {
  it('命中区间拆成「前 / 高亮 / 后」三段', () => {
    const segments = buildTextRangeSegments('abcdefghij', 2, 5);
    expect(segments).toEqual([
      { highlight: false, text: 'ab' },
      { highlight: true, text: 'cde' },
      { highlight: false, text: 'fghij' },
    ]);
  });

  it('命中区间覆盖全文时只剩一段高亮', () => {
    expect(buildTextRangeSegments('abc', 0, 3)).toEqual([
      { highlight: true, text: 'abc' },
    ]);
  });

  it('缺省 / 倒置区间视为不命中，返回整段普通文本', () => {
    expect(buildTextRangeSegments('abc', null, 2)).toEqual([
      { highlight: false, text: 'abc' },
    ]);
    expect(buildTextRangeSegments('abc', 2, null)).toEqual([
      { highlight: false, text: 'abc' },
    ]);
    expect(buildTextRangeSegments('abc', 3, 1)).toEqual([
      { highlight: false, text: 'abc' },
    ]);
  });

  it('越界区间裁剪后仍保持分段拼接等于原文', () => {
    const text = '知识库原文内容';
    const segments = buildTextRangeSegments(text, -3, 99);
    expect(segments.map((segment) => segment.text).join('')).toBe(text);
    expect(segments.filter((segment) => segment.highlight)).toHaveLength(1);
  });

  it('空文本返回空分段', () => {
    expect(buildTextRangeSegments('', 0, 1)).toEqual([]);
  });
});
