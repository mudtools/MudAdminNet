/** 聊天角色（与后端 AiChatMessage.Role 对齐） */
export type AiChatRole = 'assistant' | 'system' | 'user';

/** 聊天消息 */
export interface AiChatMessage {
  role: AiChatRole;
  content: string;
}

/** 聊天请求（sessionId 为空表示新会话） */
export interface AiChatRequest {
  sessionId?: null | string;
  messages: AiChatMessage[];
  agentCode?: null | string;
}

/** 非流式回复 */
export interface AiChatReply {
  sessionId: string;
  content: string;
  model: string;
}

/** 流式增量（SSE data 负载） */
export interface AiChatStreamChunk {
  sessionId: string;
  delta: string;
  done: boolean;
}

/** 运行时信息（GET /ai/config） */
export interface AiRuntimeInfo {
  enabled: boolean;
  model: string;
  maxMessages: number;
  sessionTtlMinutes: number;
  multiAgent: boolean;
  tools: string[];
}
