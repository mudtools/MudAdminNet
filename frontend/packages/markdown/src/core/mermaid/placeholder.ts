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
  'done' | 'error' | 'pending' | 'queued' | 'skipped' | 'truncated';

export const MERMAID_STATE_ATTR = 'data-mermaid-state';
export const MERMAID_TRUNCATED_ATTR = 'data-mermaid-truncated';

/** 提示文案（中文默认值，统一使用 textContent 写入）。 */
export const MERMAID_MESSAGES = {
  copy: '复制源码',
  copied: '已复制',
  copyFailed: '复制失败',
  diagramAriaLabel: 'Mermaid 图表',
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

export type MermaidMessages = { [K in keyof typeof MERMAID_MESSAGES]: string };

/** 共享包可注入的界面文案，端侧可传入 i18n 结果覆盖默认中文。 */
export interface MarkdownLabels {
  /** 引用角标缺少自定义名称时的兜底（index 为 1 基编号） */
  citationFallback: (index: number) => string;
  /** 普通代码块复制按钮 */
  copy: string;
  copied: string;
  copyFailed: string;
  /** 正文超长截断提示 */
  contentTruncated: string;
  /** Mermaid 图表提示与按钮文案 */
  mermaid: MermaidMessages;
}

/** 端侧可注入的部分文案覆盖（mermaid 可按字段覆盖）。 */
export type MarkdownLabelsInput = Partial<Omit<MarkdownLabels, 'mermaid'>> & {
  mermaid?: Partial<MermaidMessages>;
};

export const DEFAULT_MARKDOWN_LABELS: MarkdownLabels = {
  citationFallback: (index) => `引用 ${index}`,
  copy: '复制',
  copied: '已复制',
  copyFailed: '复制失败',
  contentTruncated: '内容过长，已截断显示',
  mermaid: MERMAID_MESSAGES,
};

/** 合并端侧注入文案与默认值；逐字段空值回退，避免显式 undefined 覆盖默认文案。 */
export function resolveMarkdownLabels(
  labels?: MarkdownLabelsInput,
): MarkdownLabels {
  return {
    citationFallback:
      labels?.citationFallback ?? DEFAULT_MARKDOWN_LABELS.citationFallback,
    copy: labels?.copy ?? DEFAULT_MARKDOWN_LABELS.copy,
    copied: labels?.copied ?? DEFAULT_MARKDOWN_LABELS.copied,
    copyFailed: labels?.copyFailed ?? DEFAULT_MARKDOWN_LABELS.copyFailed,
    contentTruncated:
      labels?.contentTruncated ?? DEFAULT_MARKDOWN_LABELS.contentTruncated,
    mermaid: {
      ...MERMAID_MESSAGES,
      ...stripUndefined(labels?.mermaid),
    },
  };
}

function stripUndefined<T extends object>(value: T | undefined): Partial<T> {
  if (!value) {
    return {};
  }
  return Object.fromEntries(
    Object.entries(value).filter(([, item]) => item !== undefined),
  ) as Partial<T>;
}

function escapeHtml(value: string): string {
  return value
    .replaceAll('&', '&amp;')
    .replaceAll('<', '&lt;')
    .replaceAll('>', '&gt;')
    .replaceAll('"', '&quot;')
    .replaceAll("'", '&#39;');
}

export function isMermaidFence(info: string): boolean {
  return /^mermaid(?:\s|$)/i.test((info ?? '').trim());
}

/**
 * 生成图表占位 HTML。
 *
 * @param sourceHtml 已转义的源码文本
 * @param options.truncated 围栏未闭合（仅在流式结束后判定）
 * @param options.messages 界面文案（默认中文）
 */
export function renderMermaidPlaceholder(
  sourceHtml: string,
  options: {
    messages?: Partial<MermaidMessages>;
    truncated?: boolean;
  } = {},
): string {
  const messages = { ...MERMAID_MESSAGES, ...options.messages };
  const truncatedAttr =
    options.truncated === true ? ` ${MERMAID_TRUNCATED_ATTR}="true"` : '';
  return [
    `<figure class="${MERMAID_FIGURE_CLASS}" ${MERMAID_STATE_ATTR}="pending"${truncatedAttr}>`,
    `<div class="${MERMAID_CANVAS_CLASS}" role="img" aria-label="${escapeHtml(messages.diagramAriaLabel)}" hidden></div>`,
    `<pre class="${MERMAID_SOURCE_CLASS}"><code class="language-mermaid">${sourceHtml}</code></pre>`,
    `<p class="${MERMAID_NOTE_CLASS}" hidden></p>`,
    `<figcaption class="${MERMAID_BAR_CLASS}" hidden>`,
    `<button type="button" data-mermaid-action="toggle" aria-expanded="false">${escapeHtml(messages.showCode)}</button>`,
    `<button type="button" data-mermaid-action="copy">${escapeHtml(messages.copy)}</button>`,
    `<button type="button" data-mermaid-action="retry" hidden>${escapeHtml(messages.retry)}</button>`,
    '</figcaption>',
    '</figure>',
  ].join('');
}
