import type {
  AiChatAttachment,
  AiChatId,
  AiChatRequest,
  AiSamplingOverride,
} from '@mud/contracts/ai';

/**
 * 构造 /ai/chat/stream 的请求体（纯函数，便于单测）。
 *
 * 服务端会话库是历史的唯一真相：每轮只提交本轮的一条 user 消息，
 * sessionId 为空表示新会话；`modelKey` 为空表示交给后端用默认模型。
 * 客户端不再拼历史——否则服务端历史 + 客户端历史会重复，且无法保证顺序与截断口径。
 * 附件只传元数据（kind/ossId/name/mimeType），字节由服务端按归属校验后重取。
 *
 * `knowledgeBaseId` 非空即「库内问答」：服务端会以该单库构造检索作用域。
 * 它与 `agentId` 互斥（同时发送会被服务端按作用域冲突拒绝），因此此处强制只保留
 * 知识库作用域，避免调用方漏改某个入口后产生 400。
 */
export function buildChatRequest(
  text: string,
  sessionId: string,
  modelKey: string,
  attachments: AiChatAttachment[] = [],
  agentId?: AiChatId | null,
  knowledgeBaseId?: AiChatId | null,
  override?: AiSamplingOverride | null,
  previewAgentVersionId?: null | number | string,
): AiChatRequest {
  const message: AiChatRequest['messages'][number] = {
    role: 'user',
    content: text,
  };
  if (attachments.length > 0) {
    message.attachments = attachments;
  }
  const scoped = knowledgeBaseId !== null && knowledgeBaseId !== undefined;
  const sampling =
    override === null || override === undefined
      ? null
      : Object.fromEntries(
          Object.entries(override).filter(([, value]) => value !== null),
        );
  return {
    sessionId: sessionId || null,
    messages: [message],
    modelKey: modelKey || null,
    agentId: scoped ? null : (agentId ?? null),
    knowledgeBaseId: scoped ? knowledgeBaseId : null,
    // 草稿预览：long 字符串化下发（服务端 Web 默认管线可反序列化）
    ...(previewAgentVersionId !== null &&
    previewAgentVersionId !== undefined &&
    previewAgentVersionId !== ''
      ? { previewAgentVersionId: String(previewAgentVersionId) }
      : {}),
    // 全空覆盖不下发，避免与服务端"缺省=快照值"语义产生歧义
    ...(sampling && Object.keys(sampling).length > 0
      ? { override: sampling }
      : {}),
  };
}
