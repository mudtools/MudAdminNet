/**
 * 链接/图片地址协议白名单。
 *
 * AI 输出属于不可信内容：`javascript:`、`data:`、`vbscript:`、`file:` 等协议
 * 一律不允许出现在 href/src 中，避免脚本注入与本地文件探测。
 */
const ALLOWED_PROTOCOLS = new Set(['http:', 'https:', 'mailto:']);

/** 相对地址解析基准：只用于判断协议，不会真正发起请求。 */
const BASE_URL = 'https://mud.local/';

/** 判断地址是否可以安全地渲染为链接或图片源（相对地址按 http(s) 处理）。 */
export function isSafeUrl(url: string): boolean {
  const value = (url ?? '').trim();
  if (!value) {
    return false;
  }
  try {
    return ALLOWED_PROTOCOLS.has(new URL(value, BASE_URL).protocol);
  } catch {
    return false;
  }
}
