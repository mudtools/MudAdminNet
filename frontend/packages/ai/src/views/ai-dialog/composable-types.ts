import type { useAiAttachments, useAiChat, useAiSessions } from '@mud/core/ai';

/** `@mud/core/ai` 对话状态机的返回类型（组合式函数只依赖这一层，不碰状态机内部） */
export type AiDialogChat = ReturnType<typeof useAiChat>;

/** `@mud/core/ai` 会话列表的返回类型 */
export type AiDialogSessions = ReturnType<typeof useAiSessions>;

/** `@mud/core/ai` 附件状态的返回类型 */
export type AiDialogAttachments = ReturnType<typeof useAiAttachments>;

/**
 * 消息列表组件暴露给壳的能力（只声明共享代码真正调用的部分）。
 * 用结构类型而非 `InstanceType<typeof ChatMessageList>`，避免共享包反向依赖组件文件。
 */
export interface AiDialogMessageList {
  scrollToBottom(): Promise<void> | void;
}
