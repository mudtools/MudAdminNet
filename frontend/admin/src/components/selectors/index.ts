/**
 * 管理端选择器数据源集合。
 *
 * 每个数据源都是无状态工厂：调用方按需创建（涉及目标知识库等上下文时传参），
 * 对象缓存由 `@mud/selectors` 按 `source.id` 统一维护。
 */
export {
  documentImportState,
  type DocumentImportState,
  type DocumentPickGroups,
  type ImportCandidate,
  pickImportableDocuments,
} from './document-import-state';
export {
  createDocumentSelectorSource,
  documentSelectorColumns,
  type DocumentSelectorOptions,
  documentStateLabels,
  documentStatusOptions,
  toDocumentSelectorItem,
} from './sources/document';
export {
  createKnowledgeSelectorSource,
  knowledgeSelectorColumns,
  knowledgeStatusOptions,
} from './sources/knowledge';
export {
  createUserSelectorSource,
  isUserInactive,
  toUserItem,
  userSelectorColumns,
  userSelectorLabels,
  type UserSelectorOptions,
  userStatusOptions,
} from './sources/user';
export type { TranslateFn } from './types';
