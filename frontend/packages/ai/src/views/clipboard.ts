/**
 * 复制文本到剪贴板。
 *
 * 实现下沉到 `@mud/markdown`（三端共用 Clipboard + execCommand 回落），
 * 这里只保留 `@mud/ai/views` 内部的稳定导入路径。
 */
export { copyText } from '@mud/markdown';
