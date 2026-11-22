import type { AiChatMessage, AiChatRequest } from '@/api/ai/chat/model';

/** 页面气泡的最小形状（只取构造请求需要的字段） */
export interface ChatBubbleLike {
  content: string;
  error?: string;
  role: 'assistant' | 'user';
}

/**
 * 构造 /ai/chat/stream 的请求体（纯函数，便于单测）：
 * - 失败/空的助手消息不下发（后端也会按 MaxMessages 截断）；
 * - 服务端已按 sessionId 保存会话快照，有会话时只发送本轮用户消息，
 *   否则模型会看到两份同样的对话；
 * - `modelKey` 为空表示交给后端用默认模型。
 */
export function buildChatRequest(
  bubbles: ChatBubbleLike[],
  sessionId: string,
  modelKey: string,
): AiChatRequest {
  const history = bubbles
    .filter((item) => (item.role === 'user' || !item.error) && item.content)
    .map(
      (item) => ({ content: item.content, role: item.role }) as AiChatMessage,
    );

  const lastUser = [...history].reverse().find((item) => item.role === 'user');
  const messages = sessionId && lastUser ? [lastUser] : history;

  return {
    sessionId: sessionId || null,
    messages,
    modelKey: modelKey || null,
  };
}
