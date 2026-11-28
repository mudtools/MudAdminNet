const ABSOLUTE_URL_PATTERN = /^[a-z][\d+.a-z-]*:/i;

/**
 * 把后端返回的存储地址解析为浏览器可直接访问的地址。
 *
 * 本地 OSS 存储返回的是站点绝对路径（如 `/upload/2026/01/01/xxx.png`），
 * 管理端/业务端/移动端都不与 Api 同源，必须补上各自的 API 前缀才能访问；
 * S3 等外部存储可能已经是完整地址，此时原样返回。
 *
 * @param url 后端返回的地址
 * @param baseUrl 当前应用的 API 基址（如 `/dev-api`、`https://api.example.com`）
 */
export function resolveStorageUrl(
  url?: null | string,
  baseUrl?: null | string,
): string {
  const value = url?.trim() ?? '';
  if (!value) {
    return '';
  }
  // 完整地址、协议相对地址、内联资源都不需要拼接
  if (
    ABSOLUTE_URL_PATTERN.test(value) ||
    value.startsWith('//') ||
    value.startsWith('data:') ||
    value.startsWith('blob:')
  ) {
    return value;
  }

  const base = baseUrl?.trim().replace(/\/+$/, '') ?? '';
  if (!base) {
    return value;
  }

  return `${base}/${value.replace(/^\/+/, '')}`;
}
