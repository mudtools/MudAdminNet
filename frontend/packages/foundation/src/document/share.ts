import type {
  ComputedDocumentShareStatus,
  DocumentShare,
} from '@mud/contracts/document';

/** 计算分享状态：取消优先，其次过期，最后次数耗尽。 */
export function getShareState(
  share: Pick<
    DocumentShare,
    | 'expireTime'
    | 'isCancelled'
    | 'isExhausted'
    | 'isExpired'
    | 'maxVisit'
    | 'visitCount'
  >,
  now = Date.now(),
): ComputedDocumentShareStatus {
  if (share.isCancelled) {
    return 'Cancelled';
  }
  const expireTime = share.expireTime
    ? new Date(share.expireTime).getTime()
    : 0;
  if (share.isExpired || (Number.isFinite(expireTime) && expireTime <= now)) {
    return 'Expired';
  }
  if (
    share.isExhausted ||
    (share.maxVisit !== null &&
      share.maxVisit !== undefined &&
      Number(share.visitCount) >= Number(share.maxVisit))
  ) {
    return 'LimitReached';
  }
  return 'Active';
}

/** 分享状态标签配色：仅展示层偏好，状态文案走 i18n，不进字典。 */
export const shareStatusColor: Record<ComputedDocumentShareStatus, string> = {
  Active: 'green',
  Cancelled: 'default',
  Expired: 'orange',
  LimitReached: 'red',
};

/** 分享码脱敏：过短时全部隐藏，避免泄露。 */
export function maskShareCode(code: string): string {
  if (code.length <= 8) {
    return '****';
  }
  return `${code.slice(0, 4)}****${code.slice(-4)}`;
}
