import type { AiChatCitation } from '@/api/ai/chat/model';

import { describe, expect, it } from 'vitest';

import { aiChatCitationKey, dedupeAiChatCitations } from '../chat-citation';

function citation(overrides: Partial<AiChatCitation> = {}): AiChatCitation {
  return {
    knowledgeId: '100',
    knowledgeName: '知识库',
    documentId: '200',
    fileName: '文件.txt',
    chunkId: '300',
    chunkNo: 1,
    snippet: '相关知识',
    score: 0.9,
    ...overrides,
  };
}

describe('dedupeAiChatCitations', () => {
  it('应按知识库文档和分段去重并保留首次展示元数据', () => {
    const first = citation();
    const duplicate = citation({
      knowledgeName: '重复名称',
      snippet: '重复片段',
      score: 0.1,
    });
    const otherChunk = citation({ chunkId: '301', chunkNo: 2 });

    expect(dedupeAiChatCitations([first, duplicate, otherChunk])).toEqual([
      first,
      otherChunk,
    ]);
  });

  it('应兼容数字和字符串雪花标识', () => {
    expect(
      aiChatCitationKey(citation({ knowledgeId: 100, chunkId: 300 })),
    ).toBe(aiChatCitationKey(citation({ knowledgeId: '100', chunkId: '300' })));
  });

  it('缺少 chunkId 时应按文档分段号和正文去重', () => {
    const missingChunkId = citation({
      chunkId: undefined as unknown as AiChatCitation['chunkId'],
    });
    const duplicate = citation({
      chunkId: undefined as unknown as AiChatCitation['chunkId'],
      snippet: ' 相关知识 ',
    });
    const otherSegment = citation({
      chunkId: undefined as unknown as AiChatCitation['chunkId'],
      chunkNo: 2,
    });

    expect(
      dedupeAiChatCitations([missingChunkId, duplicate, otherSegment]),
    ).toEqual([missingChunkId, otherSegment]);
  });

  it('空引用应返回空数组', () => {
    expect(dedupeAiChatCitations()).toEqual([]);
    expect(dedupeAiChatCitations(null)).toEqual([]);
  });
});
