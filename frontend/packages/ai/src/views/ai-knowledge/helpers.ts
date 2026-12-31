import type { ID } from '@mud/contracts';

/** 雪花 ID 在 URL query 中是字符串，比较时统一按字符串 */
export function sameId(
  left: ID | null | undefined,
  right: ID | null | undefined,
) {
  return left !== null && left !== undefined && left !== ''
    ? String(left) === String(right)
    : false;
}

/** 统一错误文案提取：Error 且 message 非空时透出原文，否则回落兜底文案 */
export function errorMessage(error: unknown, fallback: string) {
  return error instanceof Error && error.message ? error.message : fallback;
}
