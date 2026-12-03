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
});
