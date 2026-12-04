/**
 * 分享链接基址归一化：空值回退 `/`，并确保末尾有斜杠。
 * 基址由各端运行配置注入，共享包不读取构建期环境变量或浏览器全局。
 */
export function normalizeShareBaseUrl(baseUrl: string): string {
  const value = baseUrl?.trim() || '/';
  return value.endsWith('/') ? value : `${value}/`;
}

/** 分享落地页地址：`${baseUrl}s/${code}`，分享码做 URL 编码。 */
export function buildShareUrl(baseUrl: string, code: string): string {
  return `${normalizeShareBaseUrl(baseUrl)}s/${encodeURIComponent(code)}`;
}
