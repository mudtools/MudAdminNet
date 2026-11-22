/** 聊天角色（与后端 AiChatMessage.Role 对齐） */
export type AiChatRole = 'assistant' | 'system' | 'user';

/** 聊天消息 */
export interface AiChatMessage {
  role: AiChatRole;
  content: string;
}

/** 聊天请求（sessionId 为空表示新会话；modelKey 为空表示使用默认模型） */
export interface AiChatRequest {
  sessionId?: null | string;
  messages: AiChatMessage[];
  modelKey?: null | string;
}

/** 非流式回复 */
export interface AiChatReply {
  sessionId: string;
  content: string;
  /** 上游模型名 */
  model: string;
  /** 实际服务的模型标识（降级后即被降级到的模型） */
  modelKey?: null | string;
  /** 非空表示主模型首字节前失败、已单层降级（值为原模型标识） */
  degradedFrom?: null | string;
}

/** 流式增量（SSE data 负载） */
export interface AiChatStreamChunk {
  sessionId: string;
  delta: string;
  done: boolean;
  /** 实际服务的模型标识 */
  modelKey?: null | string;
  /** 非空表示已降级（值为原模型标识） */
  degradedFrom?: null | string;
}

/** 可选模型（对话页下拉；不含端点与密钥） */
export interface AiModelOption {
  modelKey: string;
  displayName: string;
  provider?: null | string;
  supportsTools: boolean;
  isDefault: boolean;
}

/** 运行时信息（GET /ai/config） */
export interface AiRuntimeInfo {
  /** 总开关开启且至少有一个启用模型 */
  enabled: boolean;
  /** 系统默认模型 */
  defaultModelKey?: null | string;
  /** 当前用户上次选择的模型（悬空时为 null） */
  userDefaultModelKey?: null | string;
  maxMessages: number;
  sessionTtlMinutes: number;
  multiAgent: boolean;
  tools: string[];
  models: AiModelOption[];
}
