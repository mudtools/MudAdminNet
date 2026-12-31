/**
 * 对话 Markdown 渲染器（三端共用）。
 *
 * 安全模型由三层构成：
 * 1. 解析层：`html: false`，原始 HTML 一律转义为文本（仅放行无属性裸 `<br>` 换行）；
 * 2. 协议层：链接/图片地址走 {@link isSafeUrl} 白名单，不安全协议降级为纯文本；
 * 3. 渲染层：默认不加载远程图片（只输出 alt 文本与可点击链接），外链补 `rel`。
 *
 * Mermaid 只在这里产出**占位结构**，不做任何异步；真正的渲染在装饰层。
 */
import type { MarkdownLabelsInput } from './mermaid/placeholder.js';

import MarkdownIt from 'markdown-it';

import {
  isMermaidFence,
  renderMermaidPlaceholder,
  resolveMarkdownLabels,
} from './mermaid/placeholder.js';
import { isSafeUrl } from './url-policy.js';

/** 单条消息参与渲染的最大字符数：超出部分截断并提示，避免长文本阻塞主线程。 */
export const MAX_MARKDOWN_LENGTH = 100_000;

export interface ChatMarkdownOptions {
  /** 是否把单个换行渲染为 `<br>`（对话场景默认 true）。 */
  breaks?: boolean;
  /** 外链是否新窗口打开（默认 true）。 */
  openLinksInNewTab?: boolean;
  /** 是否允许远程图片（默认 false，只输出 alt 文本与链接）。 */
  allowRemoteImages?: boolean;
  /** 单条内容渲染上限（默认 {@link MAX_MARKDOWN_LENGTH}）。 */
  maxLength?: number;
  /** 是否把 ```mermaid 渲染为图表占位（默认 true）。 */
  mermaid?: boolean;
  /** 界面文案覆盖（端侧可传入 i18n 结果）。 */
  labels?: MarkdownLabelsInput;
}

/** 单次渲染的运行期参数（不参与实例配置）。 */
export interface ChatMarkdownRenderOptions {
  /**
   * 未闭合围栏的起始行号（0 基）。
   * 流式结束仍停在半截围栏时，命中的 mermaid 块标记为 truncated，交给装饰层提示。
   */
  truncatedFenceLine?: number;
}

export interface ChatMarkdownRenderer {
  render(markdown: string, options?: ChatMarkdownRenderOptions): string;
}

type ResolvedOptions = Required<Omit<ChatMarkdownOptions, 'labels'>>;

const DEFAULT_OPTIONS: ResolvedOptions = {
  allowRemoteImages: false,
  breaks: true,
  maxLength: MAX_MARKDOWN_LENGTH,
  mermaid: true,
  openLinksInNewTab: true,
};

/** 创建渲染器实例：解析器配置固定，不读取任何环境变量。 */
export function createChatMarkdown(
  options: ChatMarkdownOptions = {},
): ChatMarkdownRenderer {
  const opts: ResolvedOptions = {
    allowRemoteImages:
      options.allowRemoteImages ?? DEFAULT_OPTIONS.allowRemoteImages,
    breaks: options.breaks ?? DEFAULT_OPTIONS.breaks,
    maxLength: options.maxLength ?? DEFAULT_OPTIONS.maxLength,
    mermaid: options.mermaid ?? DEFAULT_OPTIONS.mermaid,
    openLinksInNewTab:
      options.openLinksInNewTab ?? DEFAULT_OPTIONS.openLinksInNewTab,
  };
  const labels = resolveMarkdownLabels(options.labels);
  const md = new MarkdownIt({
    breaks: opts.breaks,
    html: false,
    linkify: true,
    typographer: false,
  });

  // 协议白名单放在渲染阶段逐条判定：不安全链接降级为纯文本，
  // 而不是让整行 Markdown 语法退化成未解析的原始文本。
  md.validateLink = () => true;

  const escapeHtml = md.utils.escapeHtml;

  // 表格单元格内换行常用 <br>，html:false 下它是 text token；只放行无属性裸标签，其余仍转义。
  // code_inline 与 fence/code_block 不经过 text 规则，代码中的字面量 <br> 不会被误转换。
  const BR_TAG_PATTERN = /^<br\s*\/?>$/i;
  const BR_SPLIT_PATTERN = /(<br\s*\/?>)/gi;
  md.renderer.rules.text = (tokens, index) => {
    const token = tokens[index];
    if (!token) {
      return '';
    }
    return token.content
      .split(BR_SPLIT_PATTERN)
      .map((part) => (BR_TAG_PATTERN.test(part) ? '<br>' : escapeHtml(part)))
      .join('');
  };

  md.renderer.rules.link_open = (tokens, index, renderOptions, _env, self) => {
    const token = tokens[index];
    if (!token) {
      return '';
    }
    const href = token.attrGet('href') ?? '';
    if (!isSafeUrl(href)) {
      token.attrs = (token.attrs ?? []).filter(([name]) => name !== 'href');
      token.attrSet('class', 'mud-md-link-unsafe');
      return self.renderToken(tokens, index, renderOptions);
    }
    if (opts.openLinksInNewTab) {
      token.attrSet('target', '_blank');
      token.attrSet('rel', 'noopener noreferrer');
    }
    return self.renderToken(tokens, index, renderOptions);
  };

  md.renderer.rules.image = (tokens, index) => {
    const token = tokens[index];
    if (!token) {
      return '';
    }
    const src = token.attrGet('src') ?? '';
    const alt = token.content ?? '';
    const label = escapeHtml(alt ? `[图片] ${alt}` : '[图片]');
    if (!opts.allowRemoteImages || !isSafeUrl(src)) {
      // 默认不发起远程图片请求：只保留可读的 alt 文本与（安全时的）可点击链接
      return isSafeUrl(src)
        ? `<a class="mud-md-image" href="${escapeHtml(src)}" target="_blank" rel="noopener noreferrer">${label}</a>`
        : `<span class="mud-md-image">${label}</span>`;
    }
    return `<img class="mud-md-image" src="${escapeHtml(src)}" alt="${escapeHtml(alt)}" loading="lazy" />`;
  };

  // Mermaid 围栏改写为图表占位：源码仍以转义文本保留在 <pre><code> 中，
  // 不复制源码、不写 data-* 属性，异步渲染交给装饰层。
  const defaultFence = md.renderer.rules.fence;
  md.renderer.rules.fence = (tokens, index, renderOptions, env, self) => {
    const token = tokens[index];
    if (!token) {
      return '';
    }
    if (!opts.mermaid || !isMermaidFence(token.info)) {
      return defaultFence
        ? defaultFence(tokens, index, renderOptions, env, self)
        : self.renderToken(tokens, index, renderOptions);
    }
    const truncatedLine = (env as ChatMarkdownRenderOptions | undefined)
      ?.truncatedFenceLine;
    return renderMermaidPlaceholder(escapeHtml(token.content), {
      messages: labels.mermaid,
      truncated:
        truncatedLine !== undefined && truncatedLine === token.map?.[0],
    });
  };

  return {
    render(
      markdown: string,
      renderOptions?: ChatMarkdownRenderOptions,
    ): string {
      const source = markdown ?? '';
      const truncated = source.length > opts.maxLength;
      const html = md.render(
        truncated ? source.slice(0, opts.maxLength) : source,
        renderOptions ?? {},
      );
      return truncated
        ? `${html}<p class="mud-md-truncated">${escapeHtml(labels.contentTruncated)}</p>`
        : html;
    },
  };
}

/** 默认渲染器：避免每处调用都重新创建实例。 */
const defaultRenderer = createChatMarkdown();

/** 一次性渲染（无状态调用方使用；需要自定义选项时用 {@link createChatMarkdown}）。 */
export function renderChatMarkdown(
  markdown: string,
  options?: ChatMarkdownOptions,
): string {
  return (options ? createChatMarkdown(options) : defaultRenderer).render(
    markdown,
  );
}
