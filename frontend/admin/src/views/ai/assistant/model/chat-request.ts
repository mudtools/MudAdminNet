import type {
  AiChatAttachment,
  AiChatId,
  AiChatRequest,
} from '@/api/ai/chat/model';

/**
 * 构造 /ai/chat/stream 的请求体（纯函数，便于单测）。
 *
 * 服务端会话库是历史的唯一真相（ADR-01/ADR-02）：每轮只提交本轮的一条 user 消息，
 * sessionId 为空表示新会话；`modelKey` 为空表示交给后端用默认模型。
 * 客户端不再拼历史——否则服务端历史 + 客户端历史会重复，且无法保证顺序与截断口径。
 * 附件只传元数据（kind/ossId/name/mimeType），字节由服务端按归属校验后重取（ADR-08）。
 */
export function buildChatRequest(
  text: string,
  sessionId: string,
  modelKey: string,
  attachments: AiChatAttachment[] = [],
  agentId?: AiChatId | null,
): AiChatRequest {
  const message: AiChatRequest['messages'][number] = {
    role: 'user',
    content: text,
  };
  if (attachments.length > 0) {
    message.attachments = attachments;
  }
  return {
    sessionId: sessionId || null,
    messages: [message],
    modelKey: modelKey || null,
    agentId: agentId ?? null,
  };
}
