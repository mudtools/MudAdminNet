export type { AiActiveSessionSnapshot } from './active-session.js';
export {
  clearActiveAiSession,
  readActiveAiSession,
  writeActiveAiSession,
} from './active-session.js';
export type {
  AiAttachmentUploader,
  AiPendingAttachment,
} from './attachments.js';
export { resolveAttachmentKind, useAiAttachments } from './attachments.js';
export { aiChatCitationKey, dedupeAiChatCitations } from './chat-citation.js';
export type { ChatErrorPayload } from './chat-error.js';
export { resolveChatError, resolveTransportError } from './chat-error.js';
export { buildChatRequest } from './chat-request.js';
/**
 * `@mud/core/ai`：三端共用的 AI 对话逻辑层（零 UI 依赖、零应用单例依赖）。
 *
 * 依赖全部通过工厂参数注入（见 `AiChatDeps` / `createAiApi`），
 * 因此 admin / home / APP 可以共用同一套状态机，行为一致、修一处三端生效。
 */
export type { AiChatBubble, AiChatDeps } from './chat.js';
export { useAiChat } from './chat.js';
export { isCitationIndex, resolveCitation } from './citation-index.js';
export type { CitationLocationParts } from './citation-location.js';
export {
  buildCitationLocationParts,
  formatCitationLocation,
  formatCitationScore,
} from './citation-location.js';
export type { AiApi, AiHttp, AiUploader } from './client.js';
export { AiApiPath, createAiApi, createAiUpload } from './client.js';
export type { ContextUsageSegment } from './context-usage.js';
export {
  CONTEXT_USAGE_CATEGORY_COLORS,
  CONTEXT_USAGE_CATEGORY_ORDER,
  formatCompactTokens,
  resolveContextUsageSegments,
} from './context-usage.js';
export { deriveDocumentTitle } from './document-title.js';
export type {
  AiFeedbackDeps,
  AiFeedbackNotice,
  AiTokenSummary,
} from './feedback.js';
export {
  buildCitationCopyText,
  formatDuration,
  formatFullTime,
  formatRelativeTime,
  formatTokenCount,
  formatTokenSummary,
  normalizeFeedbackPayload,
  useAiFeedback,
} from './feedback.js';
export type { HighlightSegment } from './highlight-segments.js';
export {
  buildHighlightSegments,
  buildTextRangeSegments,
  clampRange,
} from './highlight-segments.js';
export type { AiKnowledgeApi, AiKnowledgePageQuery } from './knowledge.js';
export {
  AiKnowledgeApiPath,
  aiKnowledgeChunksPath,
  aiKnowledgeContentPath,
  createAiKnowledgeApi,
} from './knowledge.js';
export type {
  AiModelChoiceItem,
  BuildModelChoicesInput,
} from './model-choices.js';
export {
  buildModelChoices,
  findAgentBoundModelKey,
  resolveEffectiveModelKey,
} from './model-choices.js';
export type { AiPendingActionRow } from './pending-actions.js';
export {
  formatPendingValue,
  pendingCompleteDetails,
  pendingCompleteRows,
  pendingStartRows,
} from './pending-actions.js';
export type { SentAttachmentSource } from './sent-attachments.js';
export { useSentAttachmentUrls } from './sent-attachments.js';
export type { AiSessionScope } from './session-selectors.js';
export { selectVisibleSessions } from './session-selectors.js';
export { useAiSessions } from './sessions.js';
export { isTextLikeFileName, resolvePdfPageNumber } from './source-view.js';
