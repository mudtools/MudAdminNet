/**
 * `@mud/ai/views`：PC 端共享对话视图（允许依赖 antdv-next）。
 *
 * 只导出"填充容器"的视图，不导出页面外壳（`Page`）、不读取应用单例：
 * admin 与 home 各自用本端外壳包裹，APP 端走 Vant 独立实现并复用 `@mud/core/ai`。
 */
export { default as AgentPicker } from './agent-picker.vue';
export { default as AiDialog } from './ai-dialog.vue';
export { default as AiKnowledgeBrowser } from './ai-knowledge-browser.vue';
export { default as CitationSourceContent } from './components/citation-source-content.vue';
export { default as CitationSourceViewer } from './components/citation-source-viewer.vue';
export { default as HighlightedSnippet } from './components/highlighted-snippet.vue';
export type { SourceChunkFocus } from './components/source-focus';
export type { AiViewConfirmOptions, AiViewContext } from './provider';
export {
  AI_VIEW_CONTEXT,
  defaultAiViewContext,
  useAiViewContext,
} from './provider';
export type { AiConfirmOptions, AiDialogPlatform } from './types';
// 高亮纯函数已下沉 @mud/core/ai（三端共用），这里只转发类型保持引用入口稳定。
export type { HighlightSegment } from '@mud/core/ai';
