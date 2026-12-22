import { describe, expect, it } from 'vitest';

import {
  buildCitationLocationParts,
  formatCitationLocation,
  formatCitationScore,
} from '../citation-location.js';

const base = {
  endPosition: 340,
  heading: '报销制度 > 发票要求',
  page: 5,
  startPosition: 120,
};

describe('buildCitationLocationParts', () => {
  it('提取页码、区间与 heading', () => {
    expect(buildCitationLocationParts(base)).toEqual({
      heading: '报销制度 > 发票要求',
      page: 5,
      range: { end: 340, start: 120 },
    });
  });

  it('缺失字段不出现在结果中', () => {
    expect(buildCitationLocationParts({})).toEqual({});
    expect(
      buildCitationLocationParts({ endPosition: null, startPosition: null }),
    ).toEqual({});
  });

  it('倒置区间与非法页码被丢弃', () => {
    expect(
      buildCitationLocationParts({ endPosition: 10, startPosition: 20 }),
    ).toEqual({});
    expect(buildCitationLocationParts({ page: 0 })).toEqual({});
    expect(buildCitationLocationParts({ page: Number.NaN })).toEqual({});
  });
});

describe('formatCitationLocation', () => {
  it('中文直出位置文案', () => {
    expect(formatCitationLocation(base)).toBe(
      '第 5 页 · 区间 120–340 · 报销制度 > 发票要求',
    );
  });

  it('只渲染已有片段', () => {
    expect(formatCitationLocation({ page: 2 })).toBe('第 2 页');
    expect(formatCitationLocation({ endPosition: 9, startPosition: 3 })).toBe(
      '区间 3–9',
    );
    expect(formatCitationLocation({})).toBe('');
  });
});

describe('formatCitationScore', () => {
  it('有限数值保留 4 位小数', () => {
    expect(formatCitationScore(0.8123456)).toBe('0.8123');
    expect(formatCitationScore(1)).toBe('1.0000');
  });

  it('非法值返回占位符', () => {
    expect(formatCitationScore(null)).toBe('-');
    expect(formatCitationScore(undefined)).toBe('-');
    expect(formatCitationScore(Number.NaN)).toBe('-');
  });
});
