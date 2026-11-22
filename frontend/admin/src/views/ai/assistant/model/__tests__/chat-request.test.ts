import { describe, expect, it } from 'vitest';

import { buildChatRequest } from '../chat-request';

describe('buildChatRequest', () => {
  it('无会话时应下发全量历史并携带 modelKey', () => {
    const request = buildChatRequest(
      [
        { content: '你好', role: 'user' },
        { content: '你好呀', role: 'assistant' },
      ],
      '',
      'deepseek-chat',
    );

    expect(request.sessionId).toBeNull();
    expect(request.modelKey).toBe('deepseek-chat');
    expect(request.messages).toHaveLength(2);
  });

  it('已有会话时只发送本轮用户消息（服务端已存快照）', () => {
    const request = buildChatRequest(
      [
        { content: '第一问', role: 'user' },
        { content: '第一答', role: 'assistant' },
        { content: '第二问', role: 'user' },
      ],
      'abc123',
      'qwen-plus',
    );

    expect(request.sessionId).toBe('abc123');
    expect(request.messages).toEqual([{ content: '第二问', role: 'user' }]);
  });

  it('modelKey 为空时应传 null（由后端取默认模型）', () => {
    const request = buildChatRequest([{ content: 'hi', role: 'user' }], '', '');

    expect(request.modelKey).toBeNull();
  });

  it('应过滤失败与空的助手消息', () => {
    const request = buildChatRequest(
      [
        { content: '问题', role: 'user' },
        { content: '', error: '限流', role: 'assistant' },
        { content: '错误残留', error: '上游失败', role: 'assistant' },
      ],
      '',
      'deepseek-chat',
    );

    expect(request.messages).toEqual([{ content: '问题', role: 'user' }]);
  });
});
