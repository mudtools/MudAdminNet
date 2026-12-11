import { describe, expect, it } from 'vitest';

import { buildHighlightSegments } from './highlight-segments';

describe('buildHighlightSegments', () => {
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
