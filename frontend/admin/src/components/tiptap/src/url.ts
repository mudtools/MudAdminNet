const ALLOWED_LINK_PROTOCOLS = new Set(['http:', 'https:', 'mailto:']);

const ALLOWED_IMAGE_PROTOCOLS = new Set(['http:', 'https:']);

/** 控制字符会干扰链接解析，直接拒绝 */
function hasControlChar(value: string): boolean {
  for (const char of value) {
    const code = char.charCodeAt(0);
    if (code <= 0x1f || code === 0x7f) {
      return true;
    }
  }
  return false;
}

function normalizeUrl(raw: string): null | string {
  const value = raw.trim();
  if (!value || hasControlChar(value)) {
    return null;
  }
  return value;
}

function resolveProtocol(value: string): null | string {
  // 协议相对地址 //host/path 沿用当前协议，按安全外部链接处理
  if (value.startsWith('//')) {
    return 'https:';
  }
  const match = /^([a-z][a-z\d+.-]*):/i.exec(value);
  if (!match) {
    return null;
  }
  return `${(match[1] ?? '').toLowerCase()}:`;
}

/** 链接地址校验：仅允许 http/https/mailto 与站内相对地址 */
export function safeLinkUrl(raw: string): null | string {
  const value = normalizeUrl(raw);
  if (!value) {
    return null;
  }
  const protocol = resolveProtocol(value);
  if (!protocol) {
    return value;
  }
  return ALLOWED_LINK_PROTOCOLS.has(protocol) ? value : null;
}

/** 图片地址校验：仅允许 http/https 与站内相对地址 */
export function safeImageUrl(raw: string): null | string {
  const value = normalizeUrl(raw);
  if (!value) {
    return null;
  }
  const protocol = resolveProtocol(value);
  if (!protocol) {
    return value;
  }
  return ALLOWED_IMAGE_PROTOCOLS.has(protocol) ? value : null;
}
