import { beforeEach, describe, expect, it, vi } from 'vitest';

import { useAiChat } from '../use-ai-chat';

const mocks = vi.hoisted(() => ({
  stream: vi.fn(),
  rollback: vi.fn(),
  remove: vi.fn(),
  savePreference: vi.fn(),
  logout: vi.fn(),
}));

vi.mock('@/utils/sse/post-stream', () => ({
  postSseStream: (...args: unknown[]) => mocks.stream(...args),
  SseStreamError: class SseStreamError extends Error {
    constructor(
      message: string,
      readonly code?: number,
    ) {
      super(message);
      this.name = 'SseStreamError';
    }
  },
}));

vi.mock('@/api/ai/chat', () => ({
  deleteAiSession: (...args: unknown[]) => mocks.remove(...args),
  rollbackAiSessionTurn: (...args: unknown[]) => mocks.rollback(...args),
  saveAiPreference: (...args: unknown[]) => mocks.savePreference(...args),
}));

vi.mock('@/api/helper', () => ({
  handleUnauthorizedLogout: (...args: unknown[]) => mocks.logout(...args),
}));

vi.mock('@/hooks/use-app-config', () => ({
  useAppConfig: () => ({ apiURL: 'http://api.test', clientId: 'cid' }),
}));

vi.mock('@/stores', () => ({
  useAccessStore: () => ({ accessToken: 'token' }),
}));

function emit(options: unknown, chunk: Record<string, unknown>) {
  (options as { onEvent: (event: unknown) => void }).onEvent({
    event: 'message',
    data: JSON.stringify(chunk),
  });
}

/** 取最近一次流式请求的参数（不存在直接失败，避免测试静默通过） */
function lastStreamOptions(): { body: any } {
  const call = mocks.stream.mock.calls.at(-1);
  if (!call) {
    throw new Error('未发起流式请求');
  }
  return call[0] as { body: any };
}

describe('useAiChat', () => {
  beforeEach(() => {
    mocks.stream.mockReset();
    mocks.rollback.mockReset();
    mocks.remove.mockReset();
  });

  it('发送时每轮只提交一条 user 消息并累积增量', async () => {
    mocks.stream.mockImplementation(async (options: unknown) => {
      emit(options, {
        sessionId: 's1',
        delta: '你好',
        done: false,
        modelKey: 'm1',
      });
      emit(options, {
        sessionId: 's1',
        delta: '世界',
        done: true,
        modelKey: 'm1',
      });
    });

    const chat = useAiChat();
    const ok = await chat.send(' 你好 ');

    expect(ok).toBe(true);
    expect(chat.sessionId.value).toBe('s1');
    expect(
      chat.messages.value.map((item) => [item.role, item.content]),
    ).toEqual([
      ['user', '你好'],
      ['assistant', '你好世界'],
    ]);

    const body = lastStreamOptions().body;
    expect(body.messages).toEqual([{ role: 'user', content: '你好' }]);
    expect(body.sessionId).toBeNull();
  });

  it('首字未产出即失败时应回滚气泡并返回 false', async () => {
    mocks.stream.mockImplementation(async (options: unknown) => {
      (options as { onEvent: (event: unknown) => void }).onEvent({
        event: 'error',
        data: JSON.stringify({ code: 'rate_limited', message: '请求过于频繁' }),
      });
    });

    const chat = useAiChat();
    const ok = await chat.send('你好');

    expect(ok).toBe(false);
    expect(chat.messages.value).toHaveLength(0);
    expect(chat.error.value).not.toBe('');
  });

  it('重新生成应先回滚服务端最后一轮再重发', async () => {
    mocks.stream.mockImplementation(async (options: unknown) => {
      emit(options, {
        sessionId: 's1',
        delta: '答复',
        done: true,
        modelKey: 'm1',
      });
    });
    mocks.rollback.mockResolvedValue(true);

    const chat = useAiChat();
    await chat.send('问题');
    mocks.stream.mockClear();
    await chat.regenerate();

    expect(mocks.rollback).toHaveBeenCalledWith('s1');
    expect(lastStreamOptions().body.messages).toEqual([
      { role: 'user', content: '问题' },
    ]);
    expect(chat.messages.value.map((item) => item.content)).toEqual([
      '问题',
      '答复',
    ]);
  });

  it('上下文重置阶段帧应展示一次性提示', async () => {
    mocks.stream.mockImplementation(async (options: unknown) => {
      emit(options, {
        sessionId: 's2',
        delta: '',
        done: false,
        phase: 'context_reset',
        phaseText: '上下文已重置',
      });
      emit(options, {
        sessionId: 's2',
        delta: '继续',
        done: true,
        modelKey: 'm1',
      });
    });

    const chat = useAiChat();
    await chat.send('新的问题');

    expect(chat.notice.value).toBe('上下文已重置');
    expect(chat.messages.value.at(-1)?.content).toBe('继续');

    chat.clearNotice();
    expect(chat.notice.value).toBe('');
  });

  it('打开历史会话应重建消息并沿用会话模型', async () => {
    const chat = useAiChat();
    chat.openSession('old-session', 'model-x', [
      { id: 'history-1', role: 'user', content: '旧问题' },
      { id: 'history-2', role: 'assistant', content: '旧回答' },
    ]);

    expect(chat.sessionId.value).toBe('old-session');
    expect(chat.modelKey.value).toBe('model-x');
    expect(chat.messages.value.map((item) => item.content)).toEqual([
      '旧问题',
      '旧回答',
    ]);
  });

  it('用户中止应保留已产出内容且不记错误', async () => {
    mocks.stream.mockImplementation(async (options: unknown) => {
      emit(options, {
        sessionId: 's1',
        delta: '半句话',
        done: false,
        modelKey: 'm1',
      });
      throw new DOMException('aborted', 'AbortError');
    });

    const chat = useAiChat();
    const ok = await chat.send('问题');

    expect(ok).toBe(true);
    expect(chat.error.value).toBe('');
    expect(chat.messages.value.at(-1)?.content).toBe('半句话');
  });

  it('阶段帧应同时写入处理时间线', async () => {
    mocks.stream.mockImplementation(async (options: unknown) => {
      emit(options, {
        sessionId: 's1',
        delta: '',
        done: false,
        phase: 'context_reset',
        phaseText: '上下文已重置',
      });
      emit(options, {
        sessionId: 's1',
        delta: '答',
        done: true,
        modelKey: 'm1',
      });
    });

    const chat = useAiChat();
    await chat.send('问题');

    expect(chat.phases.value).toEqual(['上下文已重置']);
  });

  it('编辑最后一条用户消息应回滚后按新内容重发', async () => {
    mocks.stream.mockImplementation(async (options: unknown) => {
      emit(options, {
        sessionId: 's1',
        delta: '答',
        done: true,
        modelKey: 'm1',
      });
    });
    mocks.rollback.mockResolvedValue(true);

    const chat = useAiChat();
    await chat.send('旧问题');
    const lastUser = chat.messages.value.find((item) => item.role === 'user');
    mocks.stream.mockClear();
    await chat.editResend(lastUser?.id ?? '', '新问题');

    expect(mocks.rollback).toHaveBeenCalledWith('s1');
    expect(lastStreamOptions().body.messages).toEqual([
      { role: 'user', content: '新问题' },
    ]);
  });

  it('非最后一条用户消息不允许编辑重发', async () => {
    mocks.stream.mockImplementation(async (options: unknown) => {
      emit(options, {
        sessionId: 's1',
        delta: '答',
        done: true,
        modelKey: 'm1',
      });
    });

    const chat = useAiChat();
    await chat.send('第一问');
    const firstUserId = chat.messages.value.find(
      (item) => item.role === 'user',
    )?.id;
    await chat.send('第二问');
    mocks.stream.mockClear();
    await chat.editResend(firstUserId ?? '', '改写第一问');

    expect(mocks.stream).not.toHaveBeenCalled();
  });
});
