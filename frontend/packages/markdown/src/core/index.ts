export { decorateMarkdownDom } from './dom.js';
/**
 * `@mud/markdown`：无 UI 依赖的对话 Markdown 解析与安全策略。
 *
 * 只做解析/渲染与 DOM 增强，不读取环境变量、不引用任何应用；
 * APP 通过 `@mud/markdown/vue` 使用渲染组件，PC 端可复用同一套语义。
 */
export type { ChatMarkdownOptions, ChatMarkdownRenderer } from './renderer.js';
export {
  createChatMarkdown,
  MAX_MARKDOWN_LENGTH,
  renderChatMarkdown,
} from './renderer.js';
export { hasUnclosedFence, normalizeStreamingMarkdown } from './stream.js';
export type { MarkdownTable } from './tables.js';
export { extractMarkdownTables } from './tables.js';
export { isSafeUrl } from './url-policy.js';
