function hasControlCharacters(value: string): boolean {
  return Array.from(value).some((character) => {
    const code = character.charCodeAt(0);
    return code <= 0x1f || code === 0x7f;
  });
}

/**
 * 登录后跳转的安全校验：只允许站内绝对路径，阻断 `//evil.com`、反斜杠、控制字符与协议相对地址。
 * admin / home / app 共用同一实现，避免各自口径漂移。
 */
export function resolveSafeRedirect(value: unknown, fallback: string): string {
  if (typeof value !== 'string' || value.length === 0) {
    return fallback;
  }

  let target = value;
  if (!target.startsWith('/')) {
    try {
      target = decodeURIComponent(target);
    } catch {
      return fallback;
    }
  }

  if (
    !target.startsWith('/') ||
    target.startsWith('//') ||
    target.includes('\\') ||
    hasControlCharacters(target)
  ) {
    return fallback;
  }

  return target;
}
