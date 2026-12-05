import type { AiApi } from '../client';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import { useAiChat } from '../chat';

const mocks = vi.hoisted(() => ({
  stream: vi.fn(),
  rollback: vi.fn(),
  remove: vi.fn(),
  savePreference: vi.fn(),
  logout: vi.fn(),
}));

vi.mock('../../sse/index.js', async (importOriginal) => {
  const actual = await importOriginal<typeof import('../../sse/index.js')>();
  return {
    ...actual,
    postSseStream: (...args: unknown[]) => mocks.stream(...args),
  };
});

/** 注入式 api 桩：状态机不得再直接引用某个应用的 api 模块。 */
const api = {
  deleteSession: (...args: unknown[]) => mocks.remove(...args),
  rollbackTurn: (...args: unknown[]) => mocks.rollback(...args),
  savePreference: (...args: unknown[]) => mocks.savePreference(...args),
} as unknown as AiApi;

const deps = {
  api,
  streamUrl: 'http://api.test/ai/chat/stream',
  getAccessToken: () => 'token',
  getClientId: () => 'cid',
  onUnauthorized: () => mocks.logout(),
};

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

/** 第一轮为主回答，第二轮为跨 SSE 帧返回的追问 JSON。 */
function mockTurns(recommendations: string[]) {
  let call = 0;
  mocks.stream.mockImplementation(async (options: unknown) => {
    call += 1;
    if (call === 1) {
      emit(options, {
        sessionId: 'main-session',
        delta: '主回答',
        done: true,
        modelKey: 'm1',
      });
      return;
    }
    const payload = JSON.stringify(recommendations);
    const middle = Math.floor(payload.length / 2);
    emit(options, {
      sessionId: 'recommend-session',
      delta: payload.slice(0, middle),
      done: false,
    });
    emit(options, {
      sessionId: 'recommend-session',
      delta: payload.slice(middle),
      done: true,
    });
  });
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

    const chat = useAiChat(deps);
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

    const chat = useAiChat(deps);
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

    const chat = useAiChat(deps);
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

    const chat = useAiChat(deps);
    await chat.send('新的问题');

    expect(chat.notice.value).toBe('上下文已重置');
    expect(chat.messages.value.at(-1)?.content).toBe('继续');

    chat.clearNotice();
    expect(chat.notice.value).toBe('');
  });

  it('打开历史会话应重建消息并沿用会话模型', async () => {
    const chat = useAiChat(deps);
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

    const chat = useAiChat(deps);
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

    const chat = useAiChat(deps);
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

    const chat = useAiChat(deps);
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

    const chat = useAiChat(deps);
    await chat.send('第一问');
    const firstUserId = chat.messages.value.find(
      (item) => item.role === 'user',
    )?.id;
    await chat.send('第二问');
    mocks.stream.mockClear();
    await chat.editResend(firstUserId ?? '', '改写第一问');

    expect(mocks.stream).not.toHaveBeenCalled();
  });

  it('关闭追问推荐时不发额外请求并清理旧推荐', async () => {
    mockTurns(['继续问题']);
    const chat = useAiChat(deps);
    chat.setQuestionRecommend({ enabled: true, prompt: null });
    await chat.send('第一问');
    expect(chat.recommendedQuestions.value).toEqual(['继续问题']);

    mocks.stream.mockClear();
    chat.setQuestionRecommend({ enabled: false, prompt: '忽略' });
    await chat.send('第二问');

    expect(chat.recommendedQuestions.value).toEqual([]);
    expect(mocks.stream).toHaveBeenCalledTimes(1);
  });

  it('自定义追问提示词进入独立请求且推荐不写入主会话', async () => {
    mockTurns(['如何检查日志？', '如何回滚版本？']);
    mocks.remove.mockResolvedValue(true);
    const chat = useAiChat(deps);
    chat.setAgent('agent-1');
    chat.setQuestionRecommend({ enabled: true, prompt: '只推荐运维排查问题' });

    await chat.send('服务启动失败');

    expect(mocks.stream).toHaveBeenCalledTimes(2);
    expect(mocks.stream.mock.calls[0]?.[0].body.agentId).toBe('agent-1');
    const recommendationBody = mocks.stream.mock.calls[1]?.[0].body;
    expect(recommendationBody.sessionId).toBeNull();
    expect(recommendationBody.agentId).toBeNull();
    expect(recommendationBody.messages).toHaveLength(1);
    expect(recommendationBody.messages[0].content).toContain(
      '只推荐运维排查问题',
    );
    expect(recommendationBody.messages[0].content).toContain('服务启动失败');
    expect(recommendationBody.messages[0].content).toContain('主回答');
    expect(chat.recommendedQuestions.value).toEqual([
      '如何检查日志？',
      '如何回滚版本？',
    ]);
    expect(chat.messages.value.map((item) => item.content)).toEqual([
      '服务启动失败',
      '主回答',
    ]);
    expect(mocks.remove).toHaveBeenCalledWith('recommend-session');
  });

  it('启用但未自定义提示词时使用默认推荐指令', async () => {
    mockTurns(['默认追问']);
    const chat = useAiChat(deps);
    chat.setQuestionRecommend({ enabled: true, prompt: null });

    await chat.send('你好');

    const recommendationBody = mocks.stream.mock.calls[1]?.[0].body;
    expect(recommendationBody.messages[0].content).toContain(
      '推荐 3 个用户可能继续追问的问题',
    );
    expect(chat.recommendedQuestions.value).toEqual(['默认追问']);
  });

  it('未配置追问推荐时保持原单轮链路', async () => {
    mockTurns(['不应请求']);
    const chat = useAiChat(deps);

    await chat.send('你好');

    expect(mocks.stream).toHaveBeenCalledTimes(1);
    expect(chat.recommendedQuestions.value).toEqual([]);
    expect(chat.messages.value.map((item) => item.content)).toEqual([
      '你好',
      '主回答',
    ]);
  });

  it('推荐请求失败时不影响主回答也不静默启用推荐', async () => {
    mockTurns(['不应展示']);
    const chat = useAiChat(deps);
    chat.setQuestionRecommend({ enabled: true, prompt: null });
    const original = mocks.stream.getMockImplementation();
    mocks.stream.mockImplementation(
      async (options: unknown, ...args: unknown[]) => {
        if (mocks.stream.mock.calls.length === 2) {
          throw new Error('推荐服务不可用');
        }
        return original?.(options, ...args);
      },
    );

    await expect(chat.send('你好')).resolves.toBe(true);

    expect(chat.error.value).toBe('');
    expect(chat.messages.value.at(-1)?.content).toBe('主回答');
    expect(chat.recommendedQuestions.value).toEqual([]);
  });

  it('库内问答以单库作用域发送且不与智能体同时出现', async () => {
    mocks.stream.mockImplementation(async (options: unknown) => {
      emit(options, {
        sessionId: 'kb-session',
        delta: '答',
        done: true,
        modelKey: 'm1',
        scopeKind: 'knowledge',
        scopeId: '99',
      });
    });

    const chat = useAiChat(deps);
    chat.switchScope('99');
    await chat.send('本库问题');

    const body = lastStreamOptions().body;
    expect(body.knowledgeBaseId).toBe('99');
    expect(body.agentId).toBeNull();
    expect(chat.sessionId.value).toBe('kb-session');
    expect(chat.knowledgeBaseId.value).toBe('99');
  });

  it('打开历史会话应恢复知识库作用域', () => {
    const chat = useAiChat(deps);

    chat.openSession('kb-old', 'model-x', [], null, 'knowledge', 42);

    expect(chat.sessionId.value).toBe('kb-old');
    expect(chat.knowledgeBaseId.value).toBe(42);
    expect(chat.agentId.value).toBeNull();
  });

  it('切回智能体时清空知识库作用域，避免两个作用域同传', async () => {
    mocks.stream.mockImplementation(async (options: unknown) => {
      emit(options, {
        sessionId: 's1',
        delta: '答',
        done: true,
        modelKey: 'm1',
      });
    });

    const chat = useAiChat(deps);
    chat.switchScope('99');
    chat.switchAgent('agent-1');
    expect(chat.knowledgeBaseId.value).toBeNull();

    await chat.send('智能体问题');

    const body = lastStreamOptions().body;
    expect(body.agentId).toBe('agent-1');
    expect(body.knowledgeBaseId).toBeNull();
  });
});
