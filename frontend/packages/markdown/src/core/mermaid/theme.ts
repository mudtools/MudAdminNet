/**
 * Mermaid 主题解析：从宿主容器的**实际计算样式**取色。
 *
 * 共享包不读取应用偏好、不绑定 `--mud-*` / `--ant-*` 命名：
 * PC 走 `hsl(var(--...))`，APP 走 `--mud-*`，实算样式是唯一共同事实。
 */
export interface MermaidTheme {
  /** 明暗分支，由 `<html class="dark">` 或显式入参决定 */
  background: string;
  fontFamily: string;
  lineColor: string;
  mode: 'dark' | 'light';
  primaryColor: string;
  textColor: string;
}

export type MermaidThemeMode = 'auto' | 'dark' | 'light';

const LIGHT_FALLBACK: MermaidTheme = {
  background: '#ffffff',
  fontFamily: 'inherit',
  lineColor: '#e5e7eb',
  mode: 'light',
  primaryColor: '#1677ff',
  textColor: '#1f2937',
};

const DARK_FALLBACK: MermaidTheme = {
  background: '#111827',
  fontFamily: 'inherit',
  lineColor: '#374151',
  mode: 'dark',
  primaryColor: '#4096ff',
  textColor: '#e5e7eb',
};

export function isDarkMode(doc: Document): boolean {
  return doc.documentElement?.classList.contains('dark') === true;
}

/** 把计算样式里的颜色统一转成 `#rrggbb`（Mermaid 主题变量不接受 `var()`）。 */
function toHex(value: null | string | undefined): null | string {
  const text = (value ?? '').trim().toLowerCase();
  if (!text || text === 'transparent' || text === 'none') {
    return null;
  }
  if (/^#[0-9a-f]{3}$/.test(text)) {
    return `#${[...text.slice(1)].map((char) => char + char).join('')}`;
  }
  if (/^#[0-9a-f]{6}$/.test(text)) {
    return text;
  }
  const rgb = /^rgba?\(([^)]+)\)$/.exec(text);
  if (!rgb) {
    return null;
  }
  const parts = (rgb[1] ?? '')
    .split(/[,/\s]+/)
    .map((part) => part.trim())
    .filter(Boolean);
  if (parts.length < 3) {
    return null;
  }
  const channels = parts.slice(0, 3).map((part) => {
    const numeric = part.endsWith('%')
      ? (Number.parseFloat(part) * 255) / 100
      : Number.parseFloat(part);
    if (!Number.isFinite(numeric)) {
      return 0;
    }
    return Math.min(255, Math.max(0, Math.round(numeric)));
  });
  return `#${channels.map((channel) => channel.toString(16).padStart(2, '0')).join('')}`;
}

/** 向上寻找最近的非透明背景色，避免图表画到父级渐变/卡片之上时空心。 */
function opaqueBackground(element: Element | null): null | string {
  const view = element?.ownerDocument?.defaultView;
  if (!view) {
    return null;
  }
  let current: Element | null = element;
  while (current) {
    const color = toHex(view.getComputedStyle(current).backgroundColor);
    if (color) {
      return color;
    }
    current = current.parentElement;
  }
  return null;
}

/**
 * 解析宿主的 Mermaid 主题。
 *
 * 取色失败或解析不到时回退内置浅/深两套常量，不阻断渲染。
 */
export function resolveMermaidTheme(
  root: HTMLElement,
  mode: MermaidThemeMode = 'auto',
): MermaidTheme {
  const doc = root.ownerDocument;
  const fallback =
    (mode === 'auto' ? isDarkMode(doc) : mode === 'dark')
      ? DARK_FALLBACK
      : LIGHT_FALLBACK;
  const view = doc.defaultView;
  if (!view) {
    return fallback;
  }

  // 探针挂在宿主容器内，才能命中各端自己的 Markdown 样式（链接色/边框色/字体）。
  const probe = doc.createElement('span');
  probe.setAttribute('aria-hidden', 'true');
  probe.style.cssText =
    'position:absolute;visibility:hidden;pointer-events:none;width:0;height:0;';
  const link = doc.createElement('a');
  link.href = '#';
  link.textContent = 'x';
  const cell = doc.createElement('td');
  probe.append(link, cell);
  root.append(probe);

  try {
    const base = view.getComputedStyle(root);
    const linkStyle = view.getComputedStyle(link);
    const cellStyle = view.getComputedStyle(cell);
    return {
      background: opaqueBackground(root) ?? fallback.background,
      fontFamily: base.fontFamily || fallback.fontFamily,
      lineColor:
        toHex(cellStyle.borderTopColor) ??
        toHex(cellStyle.borderBottomColor) ??
        fallback.lineColor,
      mode: fallback.mode,
      primaryColor: toHex(linkStyle.color) ?? fallback.primaryColor,
      textColor: toHex(base.color) ?? fallback.textColor,
    };
  } catch {
    return fallback;
  } finally {
    probe.remove();
  }
}

/** 主题签名：只有明暗、五个颜色与字体都相同时才复用缓存/跳过重渲染。 */
export function mermaidThemeSignature(theme: MermaidTheme): string {
  return [
    theme.mode,
    theme.primaryColor,
    theme.textColor,
    theme.background,
    theme.lineColor,
    theme.fontFamily,
  ].join('|');
}

/**
 * 监听 `<html class|style>` 变化（三端统一用 `.dark` 切换主题）。
 *
 * 每个装饰器实例各自订阅：实例数很少，MutationObserver 成本可忽略，
 * 这样无需模块级订阅者注册表，`dispose()` 后不会残留监听。
 */
export function watchMermaidTheme(onChange: () => void): () => void {
  const doc = globalThis.document;
  if (!doc?.documentElement || typeof MutationObserver !== 'function') {
    return () => {};
  }
  const observer = new MutationObserver(() => onChange());
  observer.observe(doc.documentElement, {
    attributeFilter: ['class', 'style'],
    attributes: true,
  });
  return () => observer.disconnect();
}
