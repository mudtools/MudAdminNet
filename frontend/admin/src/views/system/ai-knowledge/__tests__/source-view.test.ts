import { describe, expect, it } from 'vitest';

import {
  buildHighlightSegments,
  clampRange,
  isTextLikeFile,
  resolvePdfPageNumber,
} from '../source-view';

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

describe('buildHighlightSegments', () => {
  it('命中区间拆成「前 / 高亮 / 后」三段', () => {
    const segments = buildHighlightSegments('abcdefghij', 2, 5);
    expect(segments).toEqual([
      { highlight: false, text: 'ab' },
      { highlight: true, text: 'cde' },
      { highlight: false, text: 'fghij' },
    ]);
  });

  it('命中区间覆盖全文时只剩一段高亮', () => {
    expect(buildHighlightSegments('abc', 0, 3)).toEqual([
      { highlight: true, text: 'abc' },
    ]);
  });

  it('缺省 / 倒置区间视为不命中，返回整段普通文本', () => {
    expect(buildHighlightSegments('abc', null, 2)).toEqual([
      { highlight: false, text: 'abc' },
    ]);
    expect(buildHighlightSegments('abc', 2, null)).toEqual([
      { highlight: false, text: 'abc' },
    ]);
    expect(buildHighlightSegments('abc', 3, 1)).toEqual([
      { highlight: false, text: 'abc' },
    ]);
  });

  it('越界区间裁剪后仍保持分段拼接等于原文', () => {
    const text = '知识库原文内容';
    const segments = buildHighlightSegments(text, -3, 99);
    expect(segments.map((segment) => segment.text).join('')).toBe(text);
    expect(segments.filter((segment) => segment.highlight)).toHaveLength(1);
  });

  it('空文本返回空分段', () => {
    expect(buildHighlightSegments('', 0, 1)).toEqual([]);
  });
});

describe('isTextLikeFile', () => {
  it.each(['a.txt', 'README.MD', 'data.csv', 'notes.log'])(
    '识别文本类文件 %s',
    (fileName) => {
      expect(isTextLikeFile(fileName)).toBe(true);
    },
  );

  it.each(['a.pdf', 'a.docx', 'a.xlsx', 'noext', 'trailing.'])(
    '不识别二进制 / 无扩展名 %s',
    (fileName) => {
      expect(isTextLikeFile(fileName)).toBe(false);
    },
  );
});

describe('resolvePdfPageNumber', () => {
  it('保留合法 1 基页码', () => {
    expect(resolvePdfPageNumber(3)).toBe(3);
    expect(resolvePdfPageNumber(1)).toBe(1);
  });

  it('向下取整浮点页码', () => {
    expect(resolvePdfPageNumber(2.7)).toBe(2);
  });

  it('非法页码返回 null', () => {
    expect(resolvePdfPageNumber(null)).toBeNull();
    expect(resolvePdfPageNumber(undefined)).toBeNull();
    expect(resolvePdfPageNumber(0)).toBeNull();
    expect(resolvePdfPageNumber(-1)).toBeNull();
    expect(resolvePdfPageNumber(Number.NaN)).toBeNull();
  });
});
