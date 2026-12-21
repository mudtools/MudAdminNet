import { createApp, ref } from 'vue';

import { afterEach, describe, expect, it, vi } from 'vitest';

import { useAiSessionNavigation } from '../use-ai-session-navigation';

const mocks = vi.hoisted(() => ({
  confirm: vi.fn(),
  loadTurns: vi.fn(),
  refresh: vi.fn(),
  remove: vi.fn(),
  scroll: vi.fn(),
  toast: vi.fn(),
}));

vi.mock('@/adapters/mobile-ui', () => ({
  Dialog: { confirm: mocks.confirm },
  showToast: mocks.toast,
}));

vi.mock('@mud/core/ai', () => ({
  selectVisibleSessions: (items: unknown[]) => items,
}));

type Navigation = ReturnType<typeof useAiSessionNavigation>;

function makeChat() {
  return {
    knowledgeBaseId: ref<null | string>(null),
    loadContextUsage: vi.fn(),
    messages: ref<unknown[]>([]),
    newSession: vi.fn(),
    openSession: vi.fn(),
    sessionId: ref(''),
    streaming: ref(false),
    switchScope: vi.fn(),
  };
}

function makeSessions() {
  return {
    error: ref(''),
    hasMore: ref(false),
    loading: ref(false),
    loadTurns: mocks.loadTurns,
    refresh: mocks.refresh,
    remove: mocks.remove,
    sessions: ref<unknown[]>([]),
  };
}

let app: ReturnType<typeof createApp> | undefined;
const route = { query: {} as Record<string, string> };

function mount(
  run: (nv: Navigation) => void,
  chat = makeChat(),
  sessions = makeSessions(),
  online = true,
) {
  let nv!: Navigation;
  const root = document.createElement('div');
  document.body.append(root);
  const messageAreaRef = ref<{ scrollToBottom: typeof mocks.scroll }>();
  app = createApp({
    setup() {
      nv = useAiSessionNavigation(chat as never, sessions as never, route, {
        messageAreaRef: messageAreaRef as never,
        network: { online },
      });
      run(nv);
    },
    render: () => null,
  });
  app.mount(root);
  messageAreaRef.value = { scrollToBottom: mocks.scroll };
  return { get: () => nv, messageAreaRef };
}

afterEach(() => {
  app?.unmount();
  app = undefined;
  document.body.replaceChildren();
});

describe('useAiSessionNavigation', () => {
  it('作用域标签只区分知识库与智能体', () => {
    const { get } = mount(() => undefined);
    expect(get().sessionScopeLabel({ scopeKind: 'knowledge' } as never)).toBe(
      '知识库',
    );
    expect(get().sessionScopeLabel({ agentId: '5' } as never)).toBe('智能体');
    expect(get().sessionScopeLabel({} as never)).toBe('');
  });

  it('历史空态文案按是否有会话区分', () => {
    const sessions = makeSessions();
    const { get } = mount(() => undefined, makeChat(), sessions);
    expect(get().historyEmptyDescription.value).toBe(
      '在对话页发送第一条消息后，会话会出现在这里。',
    );
    sessions.sessions.value = [{}];
    expect(get().historyEmptyDescription.value).toBe(
      '当前作用域下没有历史会话，可切换智能体或开启新会话。',
    );
  });

  it('打开历史先开抽屉，在线时刷新列表', async () => {
    const { get } = mount(() => undefined);
    await get().openHistory();
    expect(get().historyOpen.value).toBe(true);
    expect(mocks.refresh).toHaveBeenCalledTimes(1);
  });

  it('离线打开历史不刷新', async () => {
    const { get } = mount(() => undefined, makeChat(), makeSessions(), false);
    await get().openHistory();
    expect(mocks.refresh).not.toHaveBeenCalled();
  });

  it('新建会话关闭抽屉并丢弃当前会话引用', () => {
    const chat = makeChat();
    const { get } = mount(() => undefined, chat);
    get().historyOpen.value = true;
    get().newSession();
    expect(get().historyOpen.value).toBe(false);
    expect(chat.newSession).toHaveBeenCalled();
  });

  it('作用域进入：写库名、切作用域并滚到底部', async () => {
    route.query = { knowledgeId: 'k1', knowledgeName: '制度库' };
    const chat = makeChat();
    const { get } = mount(() => undefined, chat);
    await get().applyKnowledgeScope();
    expect(get().knowledgeScopeName.value).toBe('制度库');
    expect(get().inKnowledgeScope.value).toBe(false);
    expect(chat.switchScope).toHaveBeenCalledWith('k1');
    expect(mocks.scroll).toHaveBeenCalledWith(true);
    route.query = {};
  });

  it('已在同库时不重复切换', async () => {
    route.query = { knowledgeId: 'k1' };
    const chat = makeChat();
    chat.knowledgeBaseId.value = 'k1';
    const { get } = mount(() => undefined, chat);
    await get().applyKnowledgeScope();
    expect(chat.switchScope).not.toHaveBeenCalled();
    route.query = {};
  });

  it('已有对话时先确认，取消则留在原作用域', async () => {
    route.query = { knowledgeId: 'k1' };
    const chat = makeChat();
    chat.messages.value = [{ id: 'm1' }];
    mocks.confirm.mockRejectedValueOnce(new Error('取消'));
    const { get } = mount(() => undefined, chat);
    await get().applyKnowledgeScope();
    expect(chat.switchScope).not.toHaveBeenCalled();
    route.query = {};
  });

  it('打开会话用序号丢弃过期响应', async () => {
    const chat = makeChat();
    const itemA = { sessionId: 's1', title: 'A' };
    const itemB = { sessionId: 's2', title: 'B' };
    let resolveA: (v: unknown) => void = () => {};
    let resolveB: (v: unknown) => void = () => {};
    mocks.loadTurns
      .mockReturnValueOnce(new Promise((r) => (resolveA = r)) as never)
      .mockReturnValueOnce(new Promise((r) => (resolveB = r)) as never);
    const { get } = mount(() => undefined, chat);
    const first = get().selectSession(itemA as never);
    const second = get().selectSession(itemB as never);
    resolveB([]);
    await second;
    resolveA([]);
    await first;
    expect(chat.openSession).toHaveBeenCalledTimes(1);
    expect(chat.openSession).toHaveBeenCalledWith(
      's2',
      undefined,
      [],
      undefined,
      undefined,
      undefined,
    );
    expect(chat.loadContextUsage).toHaveBeenCalled();
  });

  it('流式中打开会话先提示停止', async () => {
    const chat = makeChat();
    chat.streaming.value = true;
    const { get } = mount(() => undefined, chat);
    await get().selectSession({ sessionId: 's1' } as never);
    expect(mocks.toast).toHaveBeenCalledWith('请先停止当前生成');
    expect(mocks.loadTurns).not.toHaveBeenCalled();
  });

  it('删除会话需确认，失败时提示错误', async () => {
    mocks.confirm.mockRejectedValueOnce(new Error('取消'));
    const sessions = makeSessions();
    const { get } = mount(() => undefined, makeChat(), sessions);
    await get().removeSession({ sessionId: 's1', title: 'A' } as never);
    expect(mocks.remove).not.toHaveBeenCalled();

    mocks.confirm.mockResolvedValueOnce(undefined);
    sessions.error.value = '';
    mocks.remove.mockResolvedValueOnce(false);
    sessions.error.value = '删除失败';
    await get().removeSession({ sessionId: 's1', title: 'A' } as never);
    expect(mocks.toast).toHaveBeenCalledWith('删除失败');
  });

  it('离开当前对话前二次确认', async () => {
    const chat = makeChat();
    chat.messages.value = [{ id: 'm1' }];
    chat.sessionId.value = 'now';
    mocks.confirm.mockRejectedValueOnce(new Error('取消'));
    const { get } = mount(() => undefined, chat);
    await get().confirmSelectSession({ sessionId: 'other' } as never);
    expect(mocks.loadTurns).not.toHaveBeenCalled();
  });

  it('流式中删除当前会话被拦截并提示', async () => {
    const chat = makeChat();
    chat.streaming.value = true;
    chat.sessionId.value = 's1';
    const { get } = mount(() => undefined, chat);
    await expect(
      get().removeSession({ sessionId: 's1', title: 'A' } as never),
    ).resolves.toBe(false);
    expect(mocks.toast).toHaveBeenCalledWith('生成中，暂不能删除当前会话');
    expect(mocks.confirm).not.toHaveBeenCalled();
    expect(mocks.remove).not.toHaveBeenCalled();
  });

  it('流式中删除非当前会话不受拦截', async () => {
    const chat = makeChat();
    chat.streaming.value = true;
    chat.sessionId.value = 'now';
    mocks.confirm.mockResolvedValueOnce(undefined);
    mocks.remove.mockResolvedValueOnce(true);
    const { get } = mount(() => undefined, chat);
    await expect(
      get().removeSession({ sessionId: 'other', title: 'B' } as never),
    ).resolves.toBe(true);
    expect(mocks.remove).toHaveBeenCalledWith('other');
  });
});
