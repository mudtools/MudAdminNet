/**
 * 表格抽取统一由 `@mud/markdown` 提供（与 APP / 后续 PC 渲染共用同一份实现）。
 * 本文件只保留再导出，避免两份解析逻辑漂移。
 */
export type { MarkdownTable } from '@mud/markdown';
export { extractMarkdownTables } from '@mud/markdown';
