import type { AiChatReply, AiChatRequest, AiRuntimeInfo } from './model';

import { alovaInstance } from '@/utils/http';

enum Api {
  chat = '/ai/chat',
  config = '/ai/config',
  session = '/ai/session',
}

/**
 * AI 运行时信息（是否启用、模型、会话 TTL、工具列表）
 */
export function getAiConfig() {
  return alovaInstance.get<AiRuntimeInfo>(Api.config);
}

/**
 * 非流式对话（流式走 utils/sse/post-stream，不经 alova：alova 有 10s 超时且会解包响应）
 */
export function aiChat(data: AiChatRequest) {
  return alovaInstance.post<AiChatReply>(Api.chat, data);
}

/**
 * 清空当前用户的会话（仅清 Redis 快照，前端上下文同时丢弃）
 */
export function deleteAiSession(sessionId: string) {
  return alovaInstance.delete<boolean>(
    `${Api.session}/${encodeURIComponent(sessionId)}`,
  );
}
