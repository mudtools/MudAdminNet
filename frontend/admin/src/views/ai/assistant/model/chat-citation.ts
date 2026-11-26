import type { AiChatCitation } from '@/api/ai/chat/model';

/** 引用实体以知识库 + 文档 + 分段为主键；同片段只保留首次出现的展示元数据。 */
export function aiChatCitationKey(citation: AiChatCitation) {
  if (citation.chunkId !== null && citation.chunkId !== undefined) {
    return `${citation.knowledgeId}:${citation.documentId}:${citation.chunkId}`;
  }
  return `${citation.knowledgeId}:${citation.documentId}:${citation.chunkNo}:${citation.snippet.trim()}`;
}

export function dedupeAiChatCitations(
  citations?: AiChatCitation[] | null,
): AiChatCitation[] {
  const seen = new Set<string>();
  return (citations ?? []).filter((citation) => {
    const key = aiChatCitationKey(citation);
    if (seen.has(key)) {
      return false;
    }
    seen.add(key);
    return true;
  });
}
