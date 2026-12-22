import { describe, expect, it } from 'vitest';

import { isCitationIndex, resolveCitation } from '../citation-index.js';

const citations = [
  { chunkId: 'c1', knowledgeName: '库A' },
  { chunkId: 'c2', knowledgeName: '库B' },
];

describe('isCitationIndex', () => {
  it('接受 1..count 的整数编号', () => {
    expect(isCitationIndex(1, 2)).toBe(true);
    expect(isCitationIndex(2, 2)).toBe(true);
  });

  it('拒绝越界、非整数与非法输入', () => {
    expect(isCitationIndex(0, 2)).toBe(false);
    expect(isCitationIndex(3, 2)).toBe(false);
    expect(isCitationIndex(1.5, 2)).toBe(false);
    expect(isCitationIndex(Number.NaN, 2)).toBe(false);
  });
});

describe('resolveCitation', () => {
  it('按 1 基编号映射到 0 基下标', () => {
    expect(resolveCitation(citations, 1)).toEqual(citations[0]);
    expect(resolveCitation(citations, 2)).toEqual(citations[1]);
  });

  it('越界或空列表返回 null', () => {
    expect(resolveCitation(citations, 0)).toBeNull();
    expect(resolveCitation(citations, 3)).toBeNull();
    expect(resolveCitation(null, 1)).toBeNull();
    expect(resolveCitation(undefined, 1)).toBeNull();
    expect(resolveCitation([], 1)).toBeNull();
  });
});
