import type { AiContextUsage } from '@mud/contracts/ai';

import type { AiApi } from '../client';

import { watch } from 'vue';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import { SseStreamError } from '../../sse/index.js';
import { useAiChat } from '../chat';

const mocks = vi.hoisted(() => ({
  stream: vi.fn(),
  rollback: vi.fn(),
  remove: vi.fn(),
  savePreference: vi.fn(),
  confirmAction: vi.fn(),
  cancelAction: vi.fn(),
  pushPreempt: vi.fn(),
  pushStop: vi.fn(),
  stopChat: vi.fn(),
  appendChatInput: vi.fn(),
  chatRunState: vi.fn(),
  listOrchestrationRuns: vi.fn(),
  orchestrationPending: vi.fn(),
  resumeOrchestration: vi.fn(),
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
  contextUsage: vi.fn().mockResolvedValue(null),
  deleteSession: (...args: unknown[]) => mocks.remove(...args),
  rollbackTurn: (...args: unknown[]) => mocks.rollback(...args),
  savePreference: (...args: unknown[]) => mocks.savePreference(...args),
  confirmToolAction: (...args: unknown[]) => mocks.confirmAction(...args),
  cancelToolAction: (...args: unknown[]) => mocks.cancelAction(...args),
  pushPreempt: (...args: unknown[]) => mocks.pushPreempt(...args),
  pushStop: (...args: unknown[]) => mocks.pushStop(...args),
  stopChat: (...args: unknown[]) => mocks.stopChat(...args),
  appendChatInput: (...args: unknown[]) => mocks.appendChatInput(...args),
  chatRunState: (...args: unknown[]) => mocks.chatRunState(...args),
  listOrchestrationRuns: (...args: unknown[]) =>
    mocks.listOrchestrationRuns(...args),
  orchestrationPending: (...args: unknown[]) =>
    mocks.orchestrationPending(...args),
  resumeOrchestration: (...args: unknown[]) =>
    mocks.resumeOrchestration(...args),
  pushState: vi.fn().mockResolvedValue(null),
} as unknown as AiApi;

const deps = {
  api,
  streamUrl: 'http://api.test/ai/chat/stream',
  getAccessToken: () => 'token',
  getClientId: () => 'cid',
  onUnauthorized: () => mocks.logout(),
};

function emit(
  options: unknown,
  chunk: Record<string, unknown>,
  eventName = 'message',
) {
  (options as { onEvent: (event: unknown) => void }).onEvent({
    event: eventName,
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

/** 主回答 + 可选服务端推荐帧 / 思考帧（单次请求完成）。 */
function mockServerStream(
  options: { questions?: string[]; reasoning?: string[] } = {},
) {
  mocks.stream.mockImplementation(async (streamOptions: unknown) => {
    for (const delta of options.reasoning ?? []) {
      emit(streamOptions, {
        sessionId: 'main-session',
        delta: '',
        done: false,
        phase: 'reasoning',
        reasoningDelta: delta,
      });
    }
    emit(streamOptions, {
      sessionId: 'main-session',
      delta: '主回答',
      done: false,
      modelKey: 'm1',
    });
    if (options.questions?.length) {
      emit(streamOptions, {
        sessionId: 'main-session',
        delta: '',
        done: false,
        phase: 'recommendations',
        recommendations: options.questions,
      });
    }
    emit(streamOptions, {
      sessionId: 'main-session',
      delta: '',
      done: true,
    });
  });
}

describe('useAiChat', () => {
  beforeEach(() => {
    mocks.stream.mockReset();
    mocks.rollback.mockReset();
    mocks.remove.mockReset();
    mocks.savePreference.mockReset();
    mocks.confirmAction.mockReset();
    mocks.cancelAction.mockReset();
    mocks.pushPreempt
      .mockReset()
      .mockResolvedValue({ applied: true, status: 'active', errorCode: null });
    mocks.pushStop.mockReset().mockResolvedValue({
      applied: true,
      status: 'stopping',
      errorCode: null,
    });
    mocks.logout.mockReset();
    mocks.stopChat.mockReset().mockResolvedValue({
      applied: true,
      errorCode: null,
      status: 'stopping',
    });
    mocks.appendChatInput
      .mockReset()
      .mockResolvedValue({ applied: true, errorCode: null });
    mocks.chatRunState.mockReset().mockResolvedValue(null);
    mocks.listOrchestrationRuns.mockReset().mockResolvedValue([]);
    mocks.orchestrationPending.mockReset().mockResolvedValue(null);
    mocks.resumeOrchestration.mockReset().mockResolvedValue({
      advanced: true,
      errorCode: null,
      result: null,
    });
    vi.mocked(api.contextUsage).mockReset().mockResolvedValue(null);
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

  it('流式增量应逐帧触发响应式更新（而不是结束后一次性出现）', async () => {
    mocks.stream.mockImplementation(async (options: unknown) => {
      emit(options, {
        sessionId: 's1',
        delta: '你',
        done: false,
        modelKey: 'm1',
      });
      emit(options, {
        sessionId: 's1',
        delta: '好',
        done: true,
        modelKey: 'm1',
      });
    });

    const chat = useAiChat(deps);
    const seen: string[] = [];
    watch(
      () =>
        [...chat.messages.value]
          .reverse()
          .find((item) => item.role === 'assistant')?.content,
      (value) => {
        if (value) {
          seen.push(value);
        }
      },
      { flush: 'sync' },
    );

    await chat.send('问');

    // 若气泡不是响应式代理，增量改的是原始对象，watcher 只会在结束时看到最终值
    expect(seen).toEqual(['你', '你好']);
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

  it('零产出停止应保留可重新生成的停止态气泡', async () => {
    mocks.stream.mockImplementation(async () => {
      throw new DOMException('aborted', 'AbortError');
    });

    const chat = useAiChat(deps);
    const ok = await chat.send('问题');

    expect(ok).toBe(true);
    expect(chat.error.value).toBe('');
    expect(
      chat.messages.value.map((item) => [item.role, item.stopped]),
    ).toEqual([
      ['user', undefined],
      ['assistant', true],
    ]);
  });

  it('Push 运行标识随帧记录，运行中纠偏下发信号', async () => {
    let release!: () => void;
    const gate = new Promise<void>((resolve) => {
      release = resolve;
    });
    mocks.stream.mockImplementation(async (options: unknown) => {
      emit(options, {
        sessionId: 's1',
        delta: '推进中',
        done: false,
        modelKey: 'm1',
        pushRunId: 77,
      });
      await gate;
      emit(options, { sessionId: 's1', delta: '', done: true });
    });

    const chat = useAiChat(deps);
    const sending = chat.send('长任务');
    await vi.waitFor(() => expect(chat.pushActive.value).toBe(true));
    expect(chat.pushRunId.value).toBe(77);

    await expect(chat.preempt(' 改成按月汇总 ')).resolves.toBe(true);
    expect(mocks.pushPreempt).toHaveBeenCalledWith(77, {
      message: '改成按月汇总',
    });

    release();
    await sending;
    expect(chat.streaming.value).toBe(false);
    expect(chat.pushActive.value).toBe(false);
    // 一轮结束后清空，不得带入下一轮
    expect(chat.pushRunId.value).toBeNull();
  });

  it('纠偏与停止阶段帧使用兜底文案并进入时间线', async () => {
    mocks.stream.mockImplementation(async (options: unknown) => {
      emit(options, {
        sessionId: 's1',
        delta: '回答',
        done: false,
        pushRunId: 88,
      });
      emit(options, {
        sessionId: 's1',
        delta: '',
        done: false,
        phase: 'preempt_applied',
      });
      emit(options, {
        sessionId: 's1',
        delta: '',
        done: false,
        phase: 'stopped',
      });
      emit(options, { sessionId: 's1', delta: '', done: true });
    });

    const chat = useAiChat(deps);
    await chat.send('问题');

    expect(chat.phases.value).toContain('已应用运行纠偏');
    expect(chat.phases.value).toContain('已按你的要求停止本轮运行');
    expect(chat.notice.value).toBe('已按你的要求停止本轮运行');
    expect(chat.pushRunId.value).toBeNull();
  });

  it('纠偏未被应用时给出可读原因且返回失败', async () => {
    mocks.pushPreempt.mockResolvedValueOnce({
      applied: false,
      status: 'active',
      errorCode: 'timeout',
    });
    let release!: () => void;
    const gate = new Promise<void>((resolve) => {
      release = resolve;
    });
    mocks.stream.mockImplementation(async (options: unknown) => {
      emit(options, {
        sessionId: 's1',
        delta: 'x',
        done: false,
        pushRunId: 9,
      });
      await gate;
      emit(options, { sessionId: 's1', delta: '', done: true });
    });

    const chat = useAiChat(deps);
    const sending = chat.send('问题');
    await vi.waitFor(() => expect(chat.pushActive.value).toBe(true));

    await expect(chat.preempt('再试一次')).resolves.toBe(false);
    expect(chat.error.value).toBe('纠偏超时未被应用，请重试');

    release();
    await sending;
  });

  it('分级停止按模式下发服务端信号', async () => {
    let release!: () => void;
    const gate = new Promise<void>((resolve) => {
      release = resolve;
    });
    mocks.stream.mockImplementation(async (options: unknown) => {
      emit(options, {
        sessionId: 's1',
        delta: '半成品',
        done: false,
        pushRunId: 5,
      });
      await gate;
      emit(options, { sessionId: 's1', delta: '', done: true });
    });

    const chat = useAiChat({ ...deps, pushStopTimeoutMs: 50 });
    const sending = chat.send('问题');
    await vi.waitFor(() => expect(chat.pushActive.value).toBe(true));

    chat.stop('graceful');
    expect(mocks.pushStop).toHaveBeenCalledWith(5, { mode: 'graceful' });

    release();
    await sending;
    expect(chat.streaming.value).toBe(false);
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

  it('本轮覆盖随请求下发，一轮结束后自动清空', async () => {
    mocks.stream.mockImplementation(async (options: unknown) => {
      emit(options, {
        sessionId: 's1',
        delta: '答',
        done: true,
        modelKey: 'm1',
        effectiveParameters: { temperature: 0.7 },
      });
    });

    const chat = useAiChat(deps);
    chat.setSamplingOverride({ temperature: 0.7, topP: 0.9 });
    await chat.send('问题');

    expect(lastStreamOptions().body.override).toEqual({
      temperature: 0.7,
      topP: 0.9,
    });
    expect(chat.samplingOverride.value).toBeNull();
    expect(chat.effectiveParameters.value).toEqual({ temperature: 0.7 });
  });

  it('未设置覆盖时不下发 override 字段', async () => {
    mockServerStream();

    const chat = useAiChat(deps);
    await chat.send('问题');

    expect(lastStreamOptions().body.override).toBeUndefined();
    expect(chat.effectiveParameters.value).toBeNull();
  });

  it('子智能体调用阶段帧应进时间线且不带入一次性提示', async () => {
    mocks.stream.mockImplementation(async (options: unknown) => {
      emit(options, {
        sessionId: 's1',
        delta: '',
        done: false,
        phase: 'tool_call',
        phaseText: '正在调用子智能体「报价助手」',
        subAgent: null,
      });
      emit(options, {
        sessionId: 's1',
        delta: '',
        done: false,
        phase: 'tool_result',
        phaseText: '已调用子智能体「报价助手」（1235ms · 800/300 token）',
        subAgent: {
          name: '报价助手',
          durationMs: 1235,
          inputTokens: 800,
          outputTokens: 300,
        },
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

    expect(chat.phases.value).toEqual([
      '正在调用子智能体「报价助手」',
      '已调用子智能体「报价助手」（1235ms · 800/300 token）',
    ]);
    expect(chat.notice.value).toBe('');
  });

  it('Agentic 检索工具调用应累加轮次并同步一次性提示', async () => {
    mocks.stream.mockImplementation(async (options: unknown) => {
      emit(options, {
        sessionId: 's1',
        delta: '',
        done: false,
        phase: 'tool_call',
        phaseText: '正在调用「知识检索」',
      });
      emit(options, {
        sessionId: 's1',
        delta: '',
        done: false,
        phase: 'tool_result',
        phaseText: '知识检索完成（120ms）',
      });
      emit(options, {
        sessionId: 's1',
        delta: '',
        done: false,
        phase: 'tool_call',
        phaseText: '正在调用「知识精读」',
      });
      emit(options, {
        sessionId: 's1',
        delta: '',
        done: false,
        phase: 'tool_result',
        phaseText: '知识精读完成（80ms）',
      });
      emit(options, {
        sessionId: 's1',
        delta: '答',
        done: true,
        modelKey: 'm1',
      });
    });

    const chat = useAiChat(deps);
    await chat.send('复合问题');

    // 时间线既保留工具调用与耗时，也叠加「检索中（第 N 轮）」
    expect(chat.phases.value).toEqual([
      '正在调用「知识检索」',
      '检索中（第 1 轮）',
      '知识检索完成（120ms）',
      '正在调用「知识精读」',
      '检索中（第 2 轮）',
      '知识精读完成（80ms）',
    ]);
    // app 端无阶段条：同一文案走 notice 轻量提示
    expect(chat.notice.value).toBe('检索中（第 2 轮）');
  });

  it('导航类固定阶段文案应计入检索轮次', async () => {
    mocks.stream.mockImplementation(async (options: unknown) => {
      emit(options, {
        sessionId: 's1',
        delta: '',
        done: false,
        phase: 'tool_call',
        phaseText: '正在浏览文档目录',
      });
      emit(options, {
        sessionId: 's1',
        delta: '',
        done: false,
        phase: 'tool_result',
        phaseText: '结构导航完成（90ms）',
      });
      emit(options, {
        sessionId: 's1',
        delta: '',
        done: false,
        phase: 'tool_call',
        phaseText: '正在遍历知识图谱',
      });
      emit(options, {
        sessionId: 's1',
        delta: '',
        done: false,
        phase: 'tool_result',
        phaseText: '图谱遍历完成（110ms）',
      });
      emit(options, {
        sessionId: 's1',
        delta: '',
        done: false,
        phase: 'tool_call',
        phaseText: '正在检索知识本体',
      });
      emit(options, {
        sessionId: 's1',
        delta: '答',
        done: true,
        modelKey: 'm1',
      });
    });

    const chat = useAiChat(deps);
    await chat.send('多跳问题');

    // FR-13.1 规定的导航阶段文案不带「展示名」，同样必须被识别为检索轮次
    expect(chat.phases.value).toEqual([
      '正在浏览文档目录',
      '检索中（第 1 轮）',
      '结构导航完成（90ms）',
      '正在遍历知识图谱',
      '检索中（第 2 轮）',
      '图谱遍历完成（110ms）',
      '正在检索知识本体',
      '检索中（第 3 轮）',
    ]);
    expect(chat.notice.value).toBe('检索中（第 3 轮）');
  });

  it('非检索工具调用不计入检索轮次', async () => {
    mocks.stream.mockImplementation(async (options: unknown) => {
      emit(options, {
        sessionId: 's1',
        delta: '',
        done: false,
        phase: 'tool_call',
        phaseText: '正在调用「当前用户信息」',
      });
      emit(options, {
        sessionId: 's1',
        delta: '答',
        done: true,
        modelKey: 'm1',
      });
    });

    const chat = useAiChat(deps);
    await chat.send('我是谁');

    expect(chat.phases.value).toEqual(['正在调用「当前用户信息」']);
    expect(chat.notice.value).toBe('');
  });

  it('检索轮次计数器每轮重置', async () => {
    mocks.stream.mockImplementation(async (options: unknown) => {
      emit(options, {
        sessionId: 's1',
        delta: '',
        done: false,
        phase: 'tool_call',
        phaseText: '正在调用「知识检索」',
      });
      emit(options, {
        sessionId: 's1',
        delta: '答',
        done: true,
        modelKey: 'm1',
      });
    });

    const chat = useAiChat(deps);
    await chat.send('第一问');
    expect(chat.notice.value).toBe('检索中（第 1 轮）');

    await chat.send('第二问');
    expect(chat.phases.value).toEqual([
      '正在调用「知识检索」',
      '检索中（第 1 轮）',
    ]);
    expect(chat.notice.value).toBe('检索中（第 1 轮）');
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

  it('服务端推荐帧写入推荐问题且不额外发起请求', async () => {
    mockServerStream({ questions: ['继续问题'] });
    const chat = useAiChat(deps);
    chat.setQuestionRecommend({ enabled: true, prompt: null });
    await chat.send('第一问');

    expect(chat.recommendedQuestions.value).toEqual(['继续问题']);
    expect(mocks.stream).toHaveBeenCalledTimes(1);
  });

  it('关闭追问推荐时不展示服务端推荐并清理旧推荐', async () => {
    mockServerStream({ questions: ['继续问题'] });
    const chat = useAiChat(deps);
    chat.setQuestionRecommend({ enabled: true, prompt: null });
    await chat.send('第一问');
    expect(chat.recommendedQuestions.value).toEqual(['继续问题']);

    chat.setQuestionRecommend({ enabled: false, prompt: '忽略' });
    await chat.send('第二问');

    expect(chat.recommendedQuestions.value).toEqual([]);
    expect(mocks.stream).toHaveBeenCalledTimes(2);
  });

  it('思考帧累积到气泡且不混入正文', async () => {
    mockServerStream({ reasoning: ['先分析', '再回答'] });
    const chat = useAiChat(deps);
    await chat.send('解释一下');

    expect(chat.messages.value.at(-1)?.content).toBe('主回答');
    expect(chat.messages.value.at(-1)?.reasoning).toBe('先分析再回答');
  });

  it('没有推荐帧时保持空推荐且主回答正常', async () => {
    mockServerStream();
    const chat = useAiChat(deps);

    await chat.send('你好');

    expect(mocks.stream).toHaveBeenCalledTimes(1);
    expect(chat.recommendedQuestions.value).toEqual([]);
    expect(chat.messages.value.map((item) => item.content)).toEqual([
      '你好',
      '主回答',
    ]);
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

  it('新会话只丢弃本地上下文，不删除服务端历史', async () => {
    mockServerStream();
    const chat = useAiChat(deps);
    await chat.send('第一问');
    expect(chat.sessionId.value).toBe('main-session');

    chat.newSession();

    expect(mocks.remove).not.toHaveBeenCalled();
    expect(chat.sessionId.value).toBe('');
    expect(chat.messages.value).toHaveLength(0);
  });

  it('清空对话应删除服务端会话（不可恢复操作）', async () => {
    mockServerStream();
    mocks.remove.mockResolvedValue(true);
    const chat = useAiChat(deps);
    await chat.send('第一问');

    await chat.clear();

    expect(mocks.remove).toHaveBeenCalledWith('main-session');
    expect(chat.sessionId.value).toBe('');
    expect(chat.messages.value).toHaveLength(0);
  });

  it('切换模型应保留旧会话并记住用户偏好', async () => {
    mockServerStream();
    const chat = useAiChat(deps);
    await chat.send('第一问');

    await chat.switchModel('model-b');

    expect(mocks.remove).not.toHaveBeenCalled();
    expect(mocks.savePreference).toHaveBeenCalledWith('model-b');
    expect(chat.modelKey.value).toBe('model-b');
    expect(chat.sessionId.value).toBe('');
    expect(chat.messages.value).toHaveLength(0);
  });

  it('文档提案确认后清空卡片并返回文档 ID', async () => {
    mocks.stream.mockImplementation(async (options: unknown) => {
      emit(options, {
        sessionId: 's1',
        delta: '',
        done: false,
        pendingAction: {
          format: 'docx',
          id: 'act-1',
          summary: '将生成 Word 草稿',
          title: '季度报告',
        },
      });
      emit(options, {
        sessionId: 's1',
        delta: '已准备好提案',
        done: true,
        modelKey: 'm1',
      });
    });
    mocks.confirmAction.mockResolvedValue({
      success: true,
      message: '文档已生成',
      billCode: '88',
    });

    const chat = useAiChat(deps);
    await chat.send('生成季度报告');
    expect(chat.pendingAction.value?.id).toBe('act-1');

    await expect(chat.confirmPendingAction()).resolves.toEqual({
      success: true,
      message: '文档已生成',
      billCode: '88',
    });

    expect(mocks.confirmAction).toHaveBeenCalledWith('act-1');
    expect(chat.pendingAction.value).toBeNull();
  });

  it('文档提案取消后清空卡片并回报结果', async () => {
    mocks.stream.mockImplementation(async (options: unknown) => {
      emit(options, {
        sessionId: 's1',
        delta: '',
        done: false,
        pendingAction: {
          format: 'xlsx',
          id: 'act-2',
          summary: '将生成 Excel 草稿',
          title: '销售明细',
        },
      });
      emit(options, {
        sessionId: 's1',
        delta: '已准备好提案',
        done: true,
        modelKey: 'm1',
      });
    });
    mocks.cancelAction.mockResolvedValue(true);

    const chat = useAiChat(deps);
    await chat.send('生成销售明细');
    await expect(chat.cancelPendingAction()).resolves.toBe(true);

    expect(mocks.cancelAction).toHaveBeenCalledWith('act-2');
    expect(chat.pendingAction.value).toBeNull();
  });

  it('登录失效应交回全局处理且不显示本地错误', async () => {
    mocks.stream.mockRejectedValue(new SseStreamError('未登录', 401));

    const chat = useAiChat(deps);
    await chat.send('你好');

    expect(mocks.logout).toHaveBeenCalledTimes(1);
    expect(chat.error.value).toBe('');
  });

  it('answer_final 重写帧应整体替换正文而非追加', async () => {
    const citation = {
      chunkId: '300',
      documentId: '200',
      knowledgeId: '100',
      knowledgeName: '知识库',
      fileName: '文件.txt',
      chunkNo: 1,
      page: 2,
      snippet: '相关知识',
      score: 0.9,
      startPosition: 10,
      endPosition: 18,
    };
    mocks.stream.mockImplementation(async (options: unknown) => {
      emit(options, {
        sessionId: 's1',
        delta: '据[ID:1]所述',
        done: false,
        modelKey: 'm1',
      });
      emit(options, { delta: '据[1]所述', done: false, phase: 'answer_final' });
      emit(options, { citations: [citation], delta: '', done: true });
    });

    const chat = useAiChat(deps);
    await chat.send('问');

    const assistant = [...chat.messages.value]
      .reverse()
      .find((item) => item.role === 'assistant');
    // 追加会把流式增量重复一遍；引用以 done 帧为准（服务端绑定后的最终引用集），
    // 且随后的 done 帧不得把已重写的正文清空。
    expect(assistant?.content).toBe('据[1]所述');
    expect(assistant?.citations).toHaveLength(1);
    expect(chat.phases.value).toEqual([]);
  });

  it('中间帧的引用不算数：未引用回答 done 帧不带引用时清空', async () => {
    const citation = {
      chunkId: '300',
      documentId: '200',
      knowledgeId: '100',
      knowledgeName: '知识库',
      fileName: '文件.txt',
      chunkNo: 1,
      page: 2,
      snippet: '相关知识',
      score: 0.9,
      startPosition: 10,
      endPosition: 18,
    };
    mocks.stream.mockImplementation(async (options: unknown) => {
      // 检索注入的片段会随中间帧下发，但模型最终未引用：done 帧不带引用
      emit(options, {
        citations: [citation],
        delta: '当前用户信息如下',
        done: false,
        modelKey: 'm1',
      });
      emit(options, { delta: '', done: true });
    });

    const chat = useAiChat(deps);
    await chat.send('告诉我当前用户信息');

    const assistant = [...chat.messages.value]
      .reverse()
      .find((item) => item.role === 'assistant');
    expect(assistant?.content).toBe('当前用户信息如下');
    expect(assistant?.citations).toStrictEqual([]);
  });

  it('citations 补帧应刷新引用面板且不重复拼接正文', async () => {
    const citation = {
      chunkId: '300',
      documentId: '200',
      knowledgeId: '100',
      knowledgeName: '知识库',
      fileName: '文件.txt',
      chunkNo: 1,
      page: 2,
      snippet: '相关知识',
      score: 0.9,
      startPosition: 10,
      endPosition: 18,
    };
    const sameChunk = { ...citation, chunkNo: 1, snippet: '重复补帧' };
    mocks.stream.mockImplementation(async (options: unknown) => {
      emit(options, {
        sessionId: 's1',
        delta: '据资料所述',
        done: false,
        modelKey: 'm1',
      });
      // 引用补帧走独立事件名；服务端可能因重写与句级归因重复下发同片段
      emit(
        options,
        { citations: [citation], delta: '', phase: 'citations' },
        'citations',
      );
      emit(
        options,
        { citations: [sameChunk], delta: '', phase: 'citations' },
        'citations',
      );
      emit(options, { citations: [citation], delta: '', done: true });
    });

    const chat = useAiChat(deps);
    await chat.send('问');

    const assistant = [...chat.messages.value]
      .reverse()
      .find((item) => item.role === 'assistant');
    expect(assistant?.content).toBe('据资料所述');
    expect(assistant?.citations).toHaveLength(1);
    expect(chat.phases.value).toEqual([]);
  });

  it('done 帧应写入轮次序号与元信息，供反馈入口与元信息条消费', async () => {
    mocks.stream.mockImplementation(async (options: unknown) => {
      emit(options, {
        sessionId: 's1',
        delta: '答',
        done: false,
        modelKey: 'm-main',
        degradedFrom: 'm-origin',
      });
      emit(options, {
        sessionId: 's1',
        delta: '',
        done: true,
        assistantSeq: 7,
        completedAt: '2026-12-22T10:00:00Z',
        inputTokens: 120,
        outputTokens: 45,
        durationMs: 3200,
      });
    });

    const chat = useAiChat(deps);
    await chat.send('问题');

    const assistant = [...chat.messages.value]
      .reverse()
      .find((item) => item.role === 'assistant');
    // 元信息与落库状态只在 done 帧出现；失败/中止自然没有这些字段
    expect(assistant).toMatchObject({
      seq: 7,
      completedAt: '2026-12-22T10:00:00Z',
      inputTokens: 120,
      outputTokens: 45,
      durationMs: 3200,
      modelKey: 'm-main',
      degradedFrom: 'm-origin',
    });
  });

  it('失败或中止的助手气泡不带 seq（因此不展示反馈入口）', async () => {
    mocks.stream.mockImplementation(async () => {
      throw new DOMException('aborted', 'AbortError');
    });

    const chat = useAiChat(deps);
    await chat.send('问题');

    const assistant = [...chat.messages.value]
      .reverse()
      .find((item) => item.role === 'assistant');
    expect(assistant?.stopped).toBe(true);
    expect(assistant?.seq).toBeUndefined();
    expect(assistant?.completedAt).toBeUndefined();
  });

  it('切换会话后旧会话迟到的用量响应不得覆盖新会话用量', async () => {
    const pending = new Map<string, (value: AiContextUsage) => void>();
    vi.mocked(api.contextUsage).mockImplementation(
      (id: string) =>
        new Promise<AiContextUsage>((resolve) => {
          pending.set(id, resolve);
        }),
    );

    const chat = useAiChat(deps);
    chat.openSession('s-old', 'm1', []);
    const oldLoad = chat.loadContextUsage();
    chat.openSession('s-new', 'm1', []);
    const newLoad = chat.loadContextUsage();

    pending.get('s-new')?.({ percent: 0.2 } as AiContextUsage);
    await newLoad;
    expect(chat.contextUsage.value?.percent).toBe(0.2);

    pending.get('s-old')?.({ percent: 0.9 } as AiContextUsage);
    await oldLoad;
    expect(chat.contextUsage.value?.percent).toBe(0.2);
  });

  it('同一会话并发加载时旧序号请求的迟到成功或失败均不覆盖新结果', async () => {
    const deferreds: Array<{
      reject: (reason: unknown) => void;
      resolve: (value: AiContextUsage) => void;
    }> = [];
    vi.mocked(api.contextUsage).mockImplementation(
      () =>
        new Promise<AiContextUsage>((resolve, reject) => {
          deferreds.push({ resolve, reject });
        }),
    );

    const chat = useAiChat(deps);
    chat.openSession('s-1', 'm1', []);
    const first = chat.loadContextUsage();
    const second = chat.loadContextUsage();

    deferreds[1]?.resolve({ percent: 0.4 } as AiContextUsage);
    await second;
    expect(chat.contextUsage.value?.percent).toBe(0.4);

    deferreds[0]?.resolve({ percent: 0.95 } as AiContextUsage);
    await first;
    expect(chat.contextUsage.value?.percent).toBe(0.4);

    const third = chat.loadContextUsage();
    const fourth = chat.loadContextUsage();
    deferreds[3]?.resolve({ percent: 0.5 } as AiContextUsage);
    await fourth;
    deferreds[2]?.reject(new Error('network'));
    await third;
    expect(chat.contextUsage.value?.percent).toBe(0.5);
  });

  it('停止看门狗在切换作用域后不得中止新流', async () => {
    let releaseFirst!: () => void;
    const firstGate = new Promise<void>((resolve) => {
      releaseFirst = resolve;
    });
    let releaseSecond!: () => void;
    const secondGate = new Promise<void>((resolve) => {
      releaseSecond = resolve;
    });
    let call = 0;
    mocks.stream.mockImplementation(async (options: unknown) => {
      call += 1;
      if (call === 1) {
        emit(options, {
          sessionId: 's1',
          delta: '旧',
          done: false,
          pushRunId: 5,
        });
        await firstGate;
        emit(options, { sessionId: 's1', delta: '', done: true });
        return;
      }
      emit(options, { sessionId: 's2', delta: '新会话开头', done: false });
      await secondGate;
      emit(options, { sessionId: 's2', delta: '结束', done: true });
    });

    const chat = useAiChat({ ...deps, pushStopTimeoutMs: 20 });
    const sendingFirst = chat.send('旧问题');
    await vi.waitFor(() => expect(chat.pushActive.value).toBe(true));
    chat.stop('graceful');

    chat.switchScope('kb-2');
    const sendingSecond = chat.send('新问题');
    await vi.waitFor(() =>
      expect(
        chat.messages.value.some((item) => item.content.includes('新会话开头')),
      ).toBe(true),
    );
    releaseFirst();
    await new Promise((resolve) => setTimeout(resolve, 40));

    // 旧看门狗到期后新流仍在生成中
    expect(chat.streaming.value).toBe(true);
    releaseSecond();
    await Promise.all([sendingFirst, sendingSecond]);
    expect(chat.streaming.value).toBe(false);
  });

  it('切换作用域与智能体应清空提案、草稿与生效参数', async () => {
    mocks.stream.mockImplementation(async (options: unknown) => {
      emit(options, {
        sessionId: 's1',
        delta: '答',
        done: true,
        effectiveParameters: { temperature: 0.5 },
        modelKey: 'm1',
        pendingAction: {
          actionKind: 'document',
          detailsJson: null,
          id: 'p1',
          runId: null,
          summary: '提案',
        },
      });
    });
    const chat = useAiChat(deps);
    chat.setAgent('agent-1');
    await chat.send('问题');
    expect(chat.pendingAction.value?.id).toBe('p1');
    expect(chat.effectiveParameters.value).toEqual({ temperature: 0.5 });
    chat.setWaitingDraft({ field: 'value' });

    chat.switchScope('kb-9');
    expect(chat.pendingAction.value).toBeNull();
    expect(chat.waitingDraft.value).toEqual({});
    expect(chat.effectiveParameters.value).toBeNull();
    expect(chat.messages.value).toHaveLength(0);
    expect(chat.knowledgeBaseId.value).toBe('kb-9');

    mocks.stream.mockImplementation(async (options: unknown) => {
      emit(options, {
        sessionId: 's2',
        delta: '答',
        done: true,
        modelKey: 'm1',
        pendingAction: {
          actionKind: 'document',
          detailsJson: null,
          id: 'p2',
          runId: null,
          summary: '提案2',
        },
      });
    });
    chat.setAgent(null);
    chat.switchAgent('agent-2');
    await chat.send('问题');
    chat.setWaitingDraft({ field: 'value' });
    chat.switchAgent('agent-3');
    expect(chat.pendingAction.value).toBeNull();
    expect(chat.waitingDraft.value).toEqual({});
    expect(chat.notice.value).toContain('已切换智能体');
  });

  it('断线重连可恢复编排待办，且切换会话后迟到响应不覆盖', async () => {
    mocks.listOrchestrationRuns.mockResolvedValue([
      { runId: 'r1', status: 'WaitingForUser' },
    ]);
    mocks.orchestrationPending.mockResolvedValue({
      pendingAction: {
        actionKind: 'user_fillup',
        detailsJson: '{}',
        id: 'pa',
        runId: 'r1',
        summary: '待填',
      },
      runKey: 'k1',
    });
    const chat = useAiChat(deps);
    chat.openSession('s1', 'm1', []);
    await vi.waitFor(() => expect(chat.pendingAction.value?.id).toBe('pa'));
    expect(chat.notice.value).toBe('待填');

    const staleChat = useAiChat(deps);
    const resolvers: Array<(value: unknown) => void> = [];
    mocks.listOrchestrationRuns.mockImplementation(
      () =>
        new Promise((resolve) => {
          resolvers.push(resolve);
        }),
    );
    mocks.orchestrationPending.mockClear();
    staleChat.openSession('old', 'm1', []);
    staleChat.openSession('new', 'm1', []);
    expect(resolvers).toHaveLength(2);
    resolvers[0]?.([{ runId: 'r-old', status: 'WaitingForUser' }]);
    await Promise.resolve();
    await Promise.resolve();
    await Promise.resolve();
    expect(mocks.orchestrationPending).not.toHaveBeenCalled();
    expect(staleChat.pendingAction.value).toBeNull();
    resolvers[1]?.([]);
  });

  it('传输失败后按 runId 回源运行快照，切换会话后迟到快照不写回', async () => {
    mocks.stream.mockImplementation(async (options: unknown) => {
      emit(options, { runId: 'run-1', sessionId: 's1' }, 'run');
      throw new Error('network');
    });
    let resolveSnapshot!: (value: unknown) => void;
    mocks.chatRunState.mockImplementation(
      () =>
        new Promise((resolve) => {
          resolveSnapshot = resolve;
        }),
    );
    const chat = useAiChat(deps);
    await chat.send('问题');
    await vi.waitFor(() =>
      expect(mocks.chatRunState).toHaveBeenCalledWith('run-1'),
    );
    chat.openSession('other', 'm1', []);
    resolveSnapshot({ appendedCount: 2, runId: 'run-1', status: 'running' });
    await Promise.resolve();
    await Promise.resolve();
    expect(chat.chatRunId.value).toBeNull();
    expect(chat.chatAppendedCount.value).toBe(0);

    const currentChat = useAiChat(deps);
    await currentChat.send('问题');
    await vi.waitFor(() =>
      expect(mocks.chatRunState).toHaveBeenCalledWith('run-1'),
    );
    resolveSnapshot({ appendedCount: 2, runId: 'run-1', status: 'running' });
    await vi.waitFor(() => expect(currentChat.chatRunId.value).toBe('run-1'));
    expect(currentChat.chatRunStatus.value).toBe('running');
    expect(currentChat.chatAppendedCount.value).toBe(2);
  });

  it('运行中追加输入成功/失败与切换作用域后迟到回执不落账', async () => {
    let release!: () => void;
    const gate = new Promise<void>((resolve) => {
      release = resolve;
    });
    mocks.stream.mockImplementation(async (options: unknown) => {
      emit(options, { runId: 'run-9', sessionId: 's1' }, 'run');
      await gate;
      emit(options, { sessionId: 's1', delta: '答', done: true });
    });

    const chat = useAiChat(deps);
    const sending = chat.send('问题');
    await vi.waitFor(() => expect(chat.chatRunActive.value).toBe(true));

    mocks.appendChatInput.mockResolvedValueOnce({
      applied: true,
      errorCode: null,
    });
    await expect(chat.appendInput(' 补充 ')).resolves.toBe(true);
    expect(mocks.appendChatInput).toHaveBeenCalledWith('run-9', '补充');
    expect(chat.chatAppendedCount.value).toBe(1);
    expect(chat.notice.value).toContain('第 1 条');

    mocks.appendChatInput.mockResolvedValueOnce({
      applied: false,
      errorCode: 'input_rejected',
    });
    await expect(chat.appendInput('坏')).resolves.toBe(false);
    expect(chat.error.value).toBe('追加内容被拒绝，请修改后重试');

    let resolveAppend!: (value: unknown) => void;
    mocks.appendChatInput.mockImplementation(
      () =>
        new Promise((resolve) => {
          resolveAppend = resolve;
        }),
    );
    const late = chat.appendInput('迟到');
    chat.switchScope('kb-x');
    resolveAppend({ applied: true, errorCode: null });
    await expect(late).resolves.toBe(false);
    expect(chat.chatAppendedCount.value).toBe(0);

    release();
    await sending;
  });

  it('编排挂起确认提交草稿，填表取消仅本地收起', async () => {
    mocks.stream.mockImplementation(async (options: unknown) => {
      emit(options, {
        sessionId: 's1',
        delta: '答',
        done: true,
        modelKey: 'm1',
        pendingAction: {
          actionKind: 'user_fillup',
          detailsJson: '{}',
          id: 'pa-1',
          runId: 'run-7',
          summary: '待填',
        },
      });
    });
    const chat = useAiChat(deps);
    await chat.send('问题');
    expect(chat.pendingAction.value?.id).toBe('pa-1');

    chat.setWaitingDraft({ name: '张三' });
    mocks.orchestrationPending.mockResolvedValue({
      pendingAction: null,
      runKey: 'k1',
    });
    mocks.resumeOrchestration.mockResolvedValue({
      advanced: true,
      errorCode: null,
      result: null,
    });
    const result = await chat.confirmPendingAction();
    expect(result).toEqual({ message: '已提交，运行继续推进', success: true });
    expect(mocks.resumeOrchestration).toHaveBeenCalledWith('run-7', 'k1', {
      name: '张三',
    });
    expect(chat.pendingAction.value).toBeNull();
    expect(chat.waitingDraft.value).toEqual({});

    await chat.send('问题2');
    mocks.orchestrationPending.mockClear();
    mocks.resumeOrchestration.mockClear();
    await expect(chat.cancelPendingAction()).resolves.toBe(true);
    expect(chat.pendingAction.value).toBeNull();
    expect(mocks.orchestrationPending).not.toHaveBeenCalled();
    expect(mocks.resumeOrchestration).not.toHaveBeenCalled();
  });

  it('重新生成与编辑重发在回滚在途时防止并发重复请求', async () => {
    let resolveRollback!: () => void;
    mocks.rollback.mockImplementation(
      () =>
        new Promise<void>((resolve) => {
          resolveRollback = resolve;
        }),
    );
    mockServerStream();
    const chat = useAiChat(deps);
    chat.openSession('s1', 'm1', [
      { content: '问题', id: 'u1', role: 'user' },
      { content: '旧答', id: 'a1', role: 'assistant', seq: 1 },
    ]);

    const first = chat.regenerate();
    const second = chat.regenerate();
    resolveRollback();
    await Promise.all([first, second]);
    expect(mocks.rollback).toHaveBeenCalledTimes(1);
    expect(mocks.stream).toHaveBeenCalledTimes(1);

    mocks.rollback.mockReset();
    mocks.stream.mockReset();
    let resolveEditRollback!: () => void;
    mocks.rollback.mockImplementation(
      () =>
        new Promise<void>((resolve) => {
          resolveEditRollback = resolve;
        }),
    );
    mockServerStream();
    chat.openSession('s2', 'm1', [
      { content: '旧问题', id: 'u2', role: 'user' },
      { content: '旧答2', id: 'a2', role: 'assistant', seq: 2 },
    ]);
    const editFirst = chat.editResend('u2', '新问题');
    const editSecond = chat.editResend('u2', '另一个问题');
    resolveEditRollback();
    await Promise.all([editFirst, editSecond]);
    expect(mocks.rollback).toHaveBeenCalledTimes(1);
    expect(mocks.stream).toHaveBeenCalledTimes(1);
    expect(lastStreamOptions().body.messages[0].content).toBe('新问题');
  });

  it('no_hit 阶段应保留气泡检索阶段语义且不写入错误', async () => {
    mocks.stream.mockImplementation(async (options: unknown) => {
      emit(options, {
        sessionId: 's1',
        delta: '',
        done: false,
        phase: 'no_hit',
        phaseText: '知识库未命中相关内容',
      });
      emit(options, {
        sessionId: 's1',
        delta: '无召回回答',
        done: true,
        modelKey: 'm1',
      });
    });

    const chat = useAiChat(deps);
    await chat.send('问题');

    const assistant = [...chat.messages.value]
      .reverse()
      .find((item) => item.role === 'assistant');
    expect(assistant?.retrievalPhase).toBe('no_hit');
    expect(assistant?.error).toBeUndefined();
    expect(chat.phases.value).toContain('知识库未命中相关内容');
  });

  it('切换智能体保留 sessionId，下一轮携带原会话与新智能体', async () => {
    mockServerStream();
    const chat = useAiChat(deps);
    chat.openSession(
      'keep-session',
      'm1',
      [{ content: '旧问', id: 'u1', role: 'user' }],
      'agent-1',
      'agent',
      null,
    );
    chat.switchAgent('agent-2');

    expect(chat.sessionId.value).toBe('keep-session');
    expect(chat.agentId.value).toBe('agent-2');
    expect(chat.messages.value).toHaveLength(0);

    await chat.send('新问题');
    expect(lastStreamOptions().body).toMatchObject({
      agentId: 'agent-2',
      sessionId: 'keep-session',
    });
  });

  it('input_accepted 帧先于 HTTP ack 到达时追加计数不重复累加', async () => {
    let release!: () => void;
    const gate = new Promise<void>((resolve) => {
      release = resolve;
    });
    let streamOptions: unknown;
    mocks.stream.mockImplementation(async (options: unknown) => {
      streamOptions = options;
      emit(options, { runId: 'run-race', sessionId: 's1' }, 'run');
      await gate;
      emit(options, { sessionId: 's1', delta: '', done: true });
    });
    let resolveAck!: (value: unknown) => void;
    mocks.appendChatInput.mockImplementation(
      () =>
        new Promise((resolve) => {
          resolveAck = resolve;
        }),
    );
    const chat = useAiChat(deps);
    const sending = chat.send('问题');
    await vi.waitFor(() => expect(chat.chatRunActive.value).toBe(true));

    const pending = chat.appendInput('补充');
    emit(
      streamOptions,
      { appendedCount: 1, runId: 'run-race', status: 'running' },
      'input_accepted',
    );
    resolveAck({ applied: true, errorCode: null });
    await expect(pending).resolves.toBe(true);
    expect(chat.chatAppendedCount.value).toBe(1);
    expect(chat.notice.value).toBe('已接收追加输入（第 1 条）');

    release();
    await sending;
  });
});
