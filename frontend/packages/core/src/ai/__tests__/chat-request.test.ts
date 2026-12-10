import { describe, expect, it } from 'vitest';

import { buildChatRequest } from '../chat-request';

describe('buildChatRequest', () => {
  it('每轮只提交一条 user 消息（历史由服务端提供）', () => {
    const request = buildChatRequest('第二问', 'abc123', 'qwen-plus');

    expect(request.sessionId).toBe('abc123');
    expect(request.modelKey).toBe('qwen-plus');
    expect(request.messages).toEqual([{ content: '第二问', role: 'user' }]);
  });

  it('新会话 sessionId 与 modelKey 为空时应传 null', () => {
    const request = buildChatRequest('你好', '', '');

    expect(request.sessionId).toBeNull();
    expect(request.modelKey).toBeNull();
    expect(request.messages).toEqual([{ content: '你好', role: 'user' }]);
  });

  it('有附件时只提交元数据（不含字节）', () => {
    const request = buildChatRequest('看下这个', 'abc123', '', [
      { kind: 'text', ossId: '1761400000000020000', name: '报告.docx' },
    ]);

    expect(request.messages[0]?.attachments).toEqual([
      { kind: 'text', ossId: '1761400000000020000', name: '报告.docx' },
    ]);
    expect(JSON.stringify(request)).not.toContain('base64');
  });

  it('库内问答只提交单个知识库作用域', () => {
    const request = buildChatRequest(
      '本库问题',
      '',
      'qwen-plus',
      [],
      null,
      '99',
    );

    expect(request.knowledgeBaseId).toBe('99');
    expect(request.agentId).toBeNull();
  });

  it('同时给出智能体与知识库时强制只保留知识库作用域', () => {
    const request = buildChatRequest(
      '本库问题',
      '',
      'qwen-plus',
      [],
      'agent-1',
      '99',
    );

    expect(request.knowledgeBaseId).toBe('99');
    expect(request.agentId).toBeNull();
  });

  it('本轮覆盖只下发非空字段（全空不下发）', () => {
    const partial = buildChatRequest('问题', 'abc123', '', [], null, null, {
      temperature: 0.7,
      topP: null,
      maxOutputTokens: 1024,
    });
    expect(partial.override).toEqual({
      temperature: 0.7,
      maxOutputTokens: 1024,
    });

    const empty = buildChatRequest('问题', 'abc123', '', [], null, null, {
      temperature: null,
      topP: null,
      maxOutputTokens: null,
    });
    expect(empty.override).toBeUndefined();
  });

  it('智能体作用域下不携带知识库字段值', () => {
    const request = buildChatRequest('智能体问题', '', '', [], 'agent-1');

    expect(request.agentId).toBe('agent-1');
    expect(request.knowledgeBaseId).toBeNull();
  });
});
