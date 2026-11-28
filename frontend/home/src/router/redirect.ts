function hasControlCharacters(value: string): boolean {
  return Array.from(value).some((character) => {
    const code = character.charCodeAt(0);
    return code <= 0x1f || code === 0x7f;
  });
}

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
