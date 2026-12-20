import type { AiMyQuotaVo } from '@mud/contracts/ai';

/** 额度告警阈值：仅当有限维度剩余不足 10% 才视为「接近上限」 */
export const QUOTA_WARN_REMAIN_RATIO = 0.1;

/** 单个维度的剩余比例；0 上限表示不限，不参与告警判定 */
function remainRatio(limit: number, remaining: number): null | number {
  if (limit <= 0) {
    return null;
  }
  return remaining / limit;
}

/**
 * 今日额度是否接近上限：任一有限维度剩余不足阈值即为真。
 * 「有上限即告警」会把正常用量也标红，故按剩余比例而非上限存在性判定。
 */
export function isQuotaLimited(quota: AiMyQuotaVo | null): boolean {
  if (!quota) {
    return false;
  }
  return [
    remainRatio(quota.callLimit, quota.remainingCalls),
    remainRatio(quota.tokenLimit, quota.remainingTokens),
  ].some((ratio) => ratio !== null && ratio <= QUOTA_WARN_REMAIN_RATIO);
}
