import type { AiApi } from '../client';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import { useAiSessions } from '../sessions';

const mocks = vi.hoisted(() => ({
  compactions: vi.fn(),
  list: vi.fn(),
  turns: vi.fn(),
  remove: vi.fn(),
}));

/** 注入式 api 桩：验证状态机只依赖注入的客户端，不直接引用应用 api 模块。 */
const api = {
  compactions: (...args: unknown[]) => mocks.compactions(...args),
  deleteSession: (...args: unknown[]) => mocks.remove(...args),
  listSessions: (...args: unknown[]) => mocks.list(...args),
  sessionTurns: (...args: unknown[]) => mocks.turns(...args),
} as unknown as AiApi;

function summary(sessionId: string, title = sessionId) {
  return {
    sessionId,
    modelKey: 'm1',
    title,
    turnCount: 1,
    lastMessageAt: '2026-11-20T10:00:00Z',
  };
}

describe('useAiSessions', () => {
  beforeEach(() => {
    mocks.list.mockReset();
    mocks.turns.mockReset();
    mocks.compactions.mockReset();
    mocks.remove.mockReset();
  });

  it('刷新应写入首屏会话与总数', async () => {
    mocks.list.mockResolvedValue({
      rows: [summary('a'), summary('b')],
      total: 5,
    });

    const session = useAiSessions(api);
    await session.refresh();

    expect(mocks.list).toHaveBeenCalledWith(1, 20);
    expect(session.sessions.value.map((item) => item.sessionId)).toEqual([
      'a',
      'b',
    ]);
    expect(session.total.value).toBe(5);
    expect(session.hasMore.value).toBe(true);
  });

  it('翻页应按 sessionId 去重追加', async () => {
    mocks.list
      .mockResolvedValueOnce({ rows: [summary('a'), summary('b')], total: 3 })
      .mockResolvedValueOnce({
        rows: [summary('b'), summary('c')],
        total: 3,
      });

    const session = useAiSessions(api);
    await session.refresh();
    await session.loadMore();

    expect(mocks.list).toHaveBeenLastCalledWith(2, 20);
    expect(session.sessions.value.map((item) => item.sessionId)).toEqual([
      'a',
      'b',
      'c',
    ]);
    expect(session.hasMore.value).toBe(false);
  });

  it('删除成功后应移除会话并回退总数', async () => {
    mocks.list.mockResolvedValue({
      rows: [summary('a'), summary('b')],
      total: 2,
    });
    mocks.remove.mockResolvedValue(true);

    const session = useAiSessions(api);
    await session.refresh();

    expect(await session.remove('a')).toBe(true);
    expect(mocks.remove).toHaveBeenCalledWith('a');
    expect(session.sessions.value.map((item) => item.sessionId)).toEqual(['b']);
    expect(session.total.value).toBe(1);
  });

  it('删除失败应保留列表并给出错误', async () => {
    mocks.list.mockResolvedValue({ rows: [summary('a')], total: 1 });
    mocks.remove.mockRejectedValue(new Error('无权限'));

    const session = useAiSessions(api);
    await session.refresh();

    expect(await session.remove('a')).toBe(false);
    expect(session.sessions.value).toHaveLength(1);
    expect(session.error.value).toBe('无权限');
  });

  it('压缩记录可独立加载，失败时降级为空列表', async () => {
    mocks.compactions.mockResolvedValue([
      {
        id: 9,
        sessionId: 'a',
        throughSeq: 2,
        summary: '摘要',
        droppedTurns: 1,
        source: 'Passive',
        createdTime: '',
      },
    ]);
    const session = useAiSessions(api);
    await session.loadCompactions('a');
    expect(session.compactions.value).toHaveLength(1);

    mocks.compactions.mockRejectedValue(new Error('无权限'));
    await session.loadCompactions('a');
    expect(session.compactions.value).toEqual([]);
    expect(session.error.value).toBe('');
  });

  it('打开会话应把服务端轮次映射为气泡（含元信息与历史反馈）', async () => {
    mocks.turns.mockResolvedValue({
      sessionId: 'a',
      hasMore: false,
      turns: [
        { seq: 1, role: 'user', content: '问题', createTime: '' },
        {
          seq: 2,
          role: 'assistant',
          content: '回答',
          modelKey: 'm1',
          degradedFrom: 'm0',
          createTime: '2026-12-22T09:00:00Z',
          inputTokens: 80,
          outputTokens: 20,
          durationMs: 1500,
          feedback: {
            rating: 'bad',
            reasonTags: ['incorrect'],
            comment: '答非所问',
            updateTime: '2026-12-22T09:05:00Z',
          },
        },
      ],
    });

    const session = useAiSessions(api);
    const bubbles = await session.loadTurns('a');

    expect(mocks.turns).toHaveBeenCalledWith('a', null, 40);
    expect(bubbles).toEqual([
      { id: 'history-1', role: 'user', content: '问题', seq: 1 },
      {
        id: 'history-2',
        role: 'assistant',
        content: '回答',
        seq: 2,
        modelKey: 'm1',
        degradedFrom: 'm0',
        // 历史完成时间用轮次创建时间兜底
        completedAt: '2026-12-22T09:00:00Z',
        inputTokens: 80,
        outputTokens: 20,
        durationMs: 1500,
        feedback: {
          rating: 'bad',
          reasonTags: ['incorrect'],
          comment: '答非所问',
          updateTime: '2026-12-22T09:05:00Z',
        },
      },
    ]);
  });

  it('用户行与缺失元信息不污染气泡（避免 UI 渲染假 0）', async () => {
    mocks.turns.mockResolvedValue({
      sessionId: 'a',
      hasMore: false,
      turns: [
        { seq: 1, role: 'user', content: '问题', createTime: '' },
        {
          seq: 2,
          role: 'assistant',
          content: '回答',
          reasoningContent: '先分析再作答',
          createTime: '',
        },
      ],
    });

    const session = useAiSessions(api);
    const bubbles = await session.loadTurns('a');

    expect(mocks.turns).toHaveBeenCalledWith('a', null, 40);
    expect(bubbles[0]).toEqual({
      id: 'history-1',
      role: 'user',
      content: '问题',
      seq: 1,
    });
    expect(bubbles[1]).toEqual({
      id: 'history-2',
      role: 'assistant',
      content: '回答',
      seq: 2,
      // 已落库思考内容回放 + 历史完成时间用轮次创建时间兜底
      reasoning: '先分析再作答',
      completedAt: '',
    });
  });

  it('并发刷新时旧请求的迟到响应不得覆盖新列表', async () => {
    const resolvers: Array<(value: unknown) => void> = [];
    mocks.list.mockImplementation(
      () =>
        new Promise((resolve) => {
          resolvers.push(resolve);
        }),
    );
    const session = useAiSessions(api);
    const first = session.refresh();
    const second = session.refresh();
    expect(resolvers).toHaveLength(2);

    resolvers[1]?.({ rows: [summary('new')], total: 1 });
    await second;
    expect(session.sessions.value.map((item) => item.sessionId)).toEqual([
      'new',
    ]);
    expect(session.loading.value).toBe(false);

    resolvers[0]?.({ rows: [summary('old')], total: 99 });
    await first;
    expect(session.sessions.value.map((item) => item.sessionId)).toEqual([
      'new',
    ]);
    expect(session.total.value).toBe(1);
    expect(session.loading.value).toBe(false);
  });

  it('翻页与刷新交错时只有刷新结果生效且 loading 不被旧请求提前清除', async () => {
    mocks.list.mockResolvedValueOnce({ rows: [summary('a')], total: 5 });
    const session = useAiSessions(api);
    await session.refresh();

    const resolvers: Array<(value: unknown) => void> = [];
    mocks.list.mockImplementation(
      () =>
        new Promise((resolve) => {
          resolvers.push(resolve);
        }),
    );
    const more = session.loadMore();
    const refresh = session.refresh();
    expect(resolvers).toHaveLength(2);

    resolvers[0]?.({ rows: [summary('b')], total: 5 });
    await more;
    expect(session.loading.value).toBe(true);

    resolvers[1]?.({ rows: [summary('c')], total: 1 });
    await refresh;
    expect(session.sessions.value.map((item) => item.sessionId)).toEqual([
      'c',
    ]);
    expect(session.total.value).toBe(1);
    expect(session.loading.value).toBe(false);
  });

  it('压缩记录加载与清理时旧会话的迟到响应不得覆盖', async () => {
    const resolvers: Array<(value: unknown) => void> = [];
    mocks.compactions.mockImplementation(
      () =>
        new Promise((resolve) => {
          resolvers.push(resolve);
        }),
    );
    const session = useAiSessions(api);
    const loadA = session.loadCompactions('a');
    const loadB = session.loadCompactions('b');
    resolvers[1]?.([{ id: 'b' }]);
    await loadB;
    expect(session.compactions.value).toEqual([{ id: 'b' }]);

    resolvers[0]?.([{ id: 'a' }]);
    await loadA;
    expect(session.compactions.value).toEqual([{ id: 'b' }]);

    const loadC = session.loadCompactions('c');
    session.clearCompactions();
    resolvers[2]?.([{ id: 'c' }]);
    await loadC;
    expect(session.compactions.value).toEqual([]);
  });
});
