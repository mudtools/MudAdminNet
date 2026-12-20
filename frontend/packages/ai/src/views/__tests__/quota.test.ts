import type { AiMyQuotaVo } from '@mud/contracts/ai';

import { describe, expect, it } from 'vitest';

import { isQuotaLimited } from '../quota';

function quota(overrides: Partial<AiMyQuotaVo> = {}): AiMyQuotaVo {
  return {
    callLimit: 0,
    remainingCalls: 0,
    tokenLimit: 0,
    remainingTokens: 0,
    usedCalls: 0,
    usedTokens: 0,
    source: 'system',
    sourceName: '系统默认',
    ...overrides,
  };
}

describe('isQuotaLimited', () => {
  it('无额度数据时不告警', () => {
    expect(isQuotaLimited(null)).toBe(false);
  });

  it('两个维度都不限（上限 0）时保持中性', () => {
    expect(isQuotaLimited(quota())).toBe(false);
  });

  it('有限维度剩余不足 10% 时告警', () => {
    expect(isQuotaLimited(quota({ callLimit: 100, remainingCalls: 9 }))).toBe(
      true,
    );
  });

  it('恰好剩余 10% 视为告警边界', () => {
    expect(isQuotaLimited(quota({ tokenLimit: 10, remainingTokens: 1 }))).toBe(
      true,
    );
  });

  it('不限维度不参与判定，另一维度充足时不告警', () => {
    expect(
      isQuotaLimited(
        quota({ callLimit: 0, tokenLimit: 100, remainingTokens: 80 }),
      ),
    ).toBe(false);
  });
});
