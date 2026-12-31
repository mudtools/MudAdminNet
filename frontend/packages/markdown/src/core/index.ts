/**
 * `@mud/markdown`：无 UI 依赖的对话 Markdown 解析、安全策略与装饰管线。
 *
 * 只做解析/渲染与 DOM 增强，不读取环境变量、不引用任何应用；
 * APP 通过 `@mud/markdown/vue` 使用渲染组件，PC 端复用同一套语义与装饰协议。
 */
export { copyText } from './clipboard.js';
export type {
  MarkdownDecorator,
  MarkdownDecoratorOptions,
} from './decorator.js';
export { createMarkdownDecorator } from './decorator.js';
export type {
  MermaidOptions,
  MermaidRenderContext,
  MermaidRenderPort,
} from './mermaid/index.js';
export {
  DEFAULT_MERMAID_OPTIONS,
  MermaidRenderError,
} from './mermaid/index.js';
export type {
  MarkdownLabels,
  MarkdownLabelsInput,
  MermaidMessages,
  MermaidState,
} from './mermaid/placeholder.js';
export {
  DEFAULT_MARKDOWN_LABELS,
  isMermaidFence,
  MERMAID_MESSAGES,
  resolveMarkdownLabels,
} from './mermaid/placeholder.js';
export type { MermaidTheme, MermaidThemeMode } from './mermaid/theme.js';
export type { ChatMarkdownOptions, ChatMarkdownRenderer } from './renderer.js';
export {
  createChatMarkdown,
  MAX_MARKDOWN_LENGTH,
  renderChatMarkdown,
} from './renderer.js';
export type { PaintScheduler } from './scheduler.js';
export { createPaintScheduler } from './scheduler.js';
export type { UnclosedFence } from './stream.js';
export {
  findUnclosedFence,
  hasUnclosedFence,
  normalizeStreamingMarkdown,
} from './stream.js';
export type { MarkdownTable } from './tables.js';
export { extractMarkdownTables } from './tables.js';
export { isSafeUrl } from './url-policy.js';
