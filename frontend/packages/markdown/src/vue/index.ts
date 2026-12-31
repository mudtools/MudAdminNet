/** `@mud/markdown/vue`：无 UI 库依赖的 Markdown 渲染组件与共享编排 composable。 */
export { default as MarkdownContent } from './MarkdownContent.vue';
export type {
  MarkdownContentBindings,
  MarkdownContentRuntime,
} from './use-markdown-content.js';
export { useMarkdownContent } from './use-markdown-content.js';
