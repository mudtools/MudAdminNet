/**
 * Mermaid 图表占位结构：解析层（renderer）与装饰层（decorator）共用的 DOM 契约。
 *
 * 源码始终以转义文本保存在 `<pre><code class="language-mermaid">` 中，
 * 不写入 `data-*` 属性，避免属性注入与长度限制，也天然支持"查看源码/复制"。
 */
export const MERMAID_FIGURE_CLASS = 'mud-md-mermaid';
export const MERMAID_CANVAS_CLASS = 'mud-md-mermaid-canvas';
export const MERMAID_SOURCE_CLASS = 'mud-md-mermaid-source';
export const MERMAID_NOTE_CLASS = 'mud-md-mermaid-note';
export const MERMAID_BAR_CLASS = 'mud-md-mermaid-bar';

export const MERMAID_SELECTOR = `figure.${MERMAID_FIGURE_CLASS}`;
export const MERMAID_CANVAS_SELECTOR = `.${MERMAID_CANVAS_CLASS}`;
export const MERMAID_SOURCE_SELECTOR = `.${MERMAID_SOURCE_CLASS}`;
export const MERMAID_NOTE_SELECTOR = `.${MERMAID_NOTE_CLASS}`;
export const MERMAID_BAR_SELECTOR = `.${MERMAID_BAR_CLASS}`;

/**
 * 图表生命周期状态：
 * - `pending`   解析完成，等待装饰层处理
 * - `queued`    已进入可见性观察或渲染队列
 * - `done`      渲染完成
 * - `error`     渲染失败（保留源码，可重试）
 * - `truncated` 围栏未闭合（模型输出被截断），不渲染
 * - `skipped`   超出数量/长度上限，不渲染
 */
export type MermaidState =
  | 'done'
  | 'error'
  | 'pending'
  | 'queued'
  | 'skipped'
  | 'truncated';

export const MERMAID_STATE_ATTR = 'data-mermaid-state';
export const MERMAID_TRUNCATED_ATTR = 'data-mermaid-truncated';

/** 提示文案（中文，统一使用 textContent 写入）。 */
export const MERMAID_MESSAGES = {
  copy: '复制源码',
  copied: '已复制',
  copyFailed: '复制失败',
  loadFailed: '图表组件加载失败，已显示源码',
  retry: '重试',
  showCode: '查看源码',
  showDiagram: '查看图表',
  skippedCount: '图表数量超出上限，已显示源码',
  skippedLength: '图表源码过长，已显示源码',
  syntaxError: '图表语法错误，已显示源码',
  timeout: '图表渲染超时，已显示源码',
  truncated: '图表内容不完整，已保留源码',
} as const;

export function isMermaidFence(info: string): boolean {
  return /^mermaid(?:\s|$)/i.test((info ?? '').trim());
}

/**
 * 生成图表占位 HTML。
 *
 * @param sourceHtml 已转义的源码文本
 * @param options.truncated 围栏未闭合（仅在流式结束后判定）
 */
export function renderMermaidPlaceholder(
  sourceHtml: string,
  options: { truncated?: boolean } = {},
): string {
  const truncatedAttr =
    options.truncated === true ? ` ${MERMAID_TRUNCATED_ATTR}="true"` : '';
  return [
    `<figure class="${MERMAID_FIGURE_CLASS}" ${MERMAID_STATE_ATTR}="pending"${truncatedAttr}>`,
    `<div class="${MERMAID_CANVAS_CLASS}" role="img" aria-label="Mermaid 图表" hidden></div>`,
    `<pre class="${MERMAID_SOURCE_CLASS}"><code class="language-mermaid">${sourceHtml}</code></pre>`,
    `<p class="${MERMAID_NOTE_CLASS}" hidden></p>`,
    `<figcaption class="${MERMAID_BAR_CLASS}" hidden>`,
    '<button type="button" data-mermaid-action="toggle" aria-expanded="false">查看源码</button>',
    '<button type="button" data-mermaid-action="copy">复制源码</button>',
    '<button type="button" data-mermaid-action="retry" hidden>重试</button>',
    '</figcaption>',
    '</figure>',
  ].join('');
}
