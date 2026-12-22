import { describe, expect, it } from 'vitest';

import { isTextLikeFileName, resolvePdfPageNumber } from '../source-view.js';

const textLikeNames = ['a.txt', 'README.MD', 'data.csv', 'notes.log'];
const binaryNames = ['a.pdf', 'a.docx', 'a.xlsx', 'noext', 'trailing.'];

describe('isTextLikeFileName', () => {
  it('识别 foundation 文本类扩展名', () => {
    for (const fileName of textLikeNames) {
      expect(isTextLikeFileName(fileName)).toBe(true);
    }
  });

  it('不识别二进制 / 无扩展名', () => {
    for (const fileName of binaryNames) {
      expect(isTextLikeFileName(fileName)).toBe(false);
    }
  });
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
