import type { AiSessionSummaryItem } from '@mud/contracts/ai';

import type { AiDialogPlatform } from '../../types';
import type { AiDialogChat, AiDialogSessions } from '../composable-types';
import type { AiDialogProps } from '../dialog-props';

import { computed, nextTick, reactive, ref } from 'vue';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import { useAiDialogSessions } from '../composables/use-ai-dialog-sessions';

const messageMock = vi.hoisted(() => ({
  error: vi.fn(),
  success: vi.fn(),
  warning: vi.fn(),
}));

vi.mock('antdv-next', () => ({ message: messageMock }));

const ACTIVE_SESSION_KEY = 'mud:ai:active-session';

function createChat() {
  return {
    agentId: ref<null | string>(null),
    clear: vi.fn(async () => {}),
    error: ref(''),
    knowledgeBaseId: ref<null | string>(null),
    loadContextUsage: vi.fn(async () => {}),
    modelKey: ref(''),
    newSession: vi.fn(),
    openSession: vi.fn(),
    sessionId: ref(''),
    streaming: ref(false),
    switchAgent: vi.fn(async () => {}),
    switchScope: vi.fn(),
  };
}

function createSessions() {
  const sessions = ref<AiSessionSummaryItem[]>([]);
  const total = ref(0);
  return {
    clearCompactions: vi.fn(),
    compactions: ref([]),
    error: ref(''),
    hasMore: computed(() => sessions.value.length < total.value),
    loadCompactions: vi.fn(async () => {}),
    loadMore: vi.fn(async () => {}),
    loadTurns: vi.fn(async () => []),
    loading: ref(false),
    refresh: vi.fn(async () => {}),
    remove: vi.fn(async () => true),
    sessions,
    total,
  };
}

function createPlatform() {
  return {
    api: {},
    getAccessToken: () => null,
    getClientId: () => null,
    hasPermission: () => false,
    streamUrl: '',
  };
}

function createProps(overrides: Partial<AiDialogProps> = {}) {
  return reactive({
    embedded: false,
    enableAgentPicker: true,
    initialAgentId: null,
    initialPrompt: null,
    knowledgeBaseId: null,
    lockAgent: false,
    platform: createPlatform() as unknown as AiDialogPlatform,
    previewAgentBasic: null,
    previewAgentVersionId: null,
    scopeName: '',
    showSessionSidebar: true,
    ...overrides,
  }) as AiDialogProps;
}

function createHarness(
  props: AiDialogProps,
  chat = createChat(),
  sessions = createSessions(),
) {
  const messageListRef = {
    value: { scrollToBottom: vi.fn(async () => {}) },
  };
  const picking = ref(false);
  const quickSend = vi.fn(async () => {});
  const composable = useAiDialogSessions(
    chat as unknown as AiDialogChat,
    sessions as unknown as AiDialogSessions,
    props,
    {
      messageListRef,
      picking,
      quickSend,
    },
  );
  return { chat, composable, messageListRef, picking, quickSend, sessions };
}

describe('use-ai-dialog-sessions', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    globalThis.localStorage.clear();
    vi.useRealTimers();
  });

  it('按知识库作用域过滤可见会话，并在作用域变化时切换聊天范围', async () => {
    const props = createProps({ knowledgeBaseId: 'kb-1' });
    const sessions = createSessions();
    sessions.sessions.value = [
      {
        agentId: null,
        modelKey: 'm1',
        scopeId: 'kb-1',
        scopeKind: 'knowledge',
        sessionId: 's1',
      },
      {
        agentId: 'a1',
        modelKey: 'm1',
        scopeId: 'kb-2',
        scopeKind: 'knowledge',
        sessionId: 's2',
      },
      {
        agentId: 'a1',
        modelKey: 'm1',
        scopeId: null,
        scopeKind: 'agent',
        sessionId: 's3',
      },
    ] as never;
    const chat = createChat();
    const { composable } = createHarness(props, chat, sessions);
    const visible = computed(() =>
      composable.visibleSessions.value.map((item) => item.sessionId),
    );
    expect(visible.value).toEqual(['s1']);
    expect(chat.switchScope).toHaveBeenCalledWith('kb-1');

    props.knowledgeBaseId = 'kb-2';
    await nextTick();
    expect(chat.switchScope).toHaveBeenLastCalledWith('kb-2');
  });

  it('一轮生成结束后刷新压缩记录', async () => {
    const { chat, composable, sessions } = createHarness(createProps());
    chat.sessionId.value = 's1';
    chat.streaming.value = true;
    await nextTick();
    chat.streaming.value = false;
    await nextTick();

    expect(sessions.loadCompactions).toHaveBeenCalledWith('s1');
    expect(composable.compactions.value).toEqual([]);
  });

  it('活动会话定位随绑定元数据写入本地，切到空会话时清理', async () => {
    const { chat } = createHarness(createProps());
    chat.modelKey.value = 'm1';
    chat.agentId.value = 'a1';
    chat.sessionId.value = 's1';
    await nextTick();

    const raw = globalThis.localStorage.getItem(ACTIVE_SESSION_KEY);
    expect(raw).not.toBeNull();
    expect(JSON.parse(raw as string)).toMatchObject({
      agentId: 'a1',
      modelKey: 'm1',
      sessionId: 's1',
    });

    chat.sessionId.value = '';
    await nextTick();
    expect(globalThis.localStorage.getItem(ACTIVE_SESSION_KEY)).toBeNull();
  });

  it('恢复失败且快照在重试窗口内时按 400ms 重试一次', async () => {
    vi.useFakeTimers();
    const { chat, composable, sessions } = createHarness(createProps());
    sessions.loadTurns
      .mockResolvedValueOnce([])
      .mockResolvedValueOnce([
        { content: '你好', id: 'u1', role: 'user' },
      ] as never);

    const candidate = {
      agentId: null,
      modelKey: 'm1',
      savedAt: Date.now(),
      scopeId: null,
      scopeKind: 'agent',
      sessionId: 's1',
    };
    const restoring = composable.restoreActiveSession(candidate);
    await vi.advanceTimersByTimeAsync(400);
    const restored = await restoring;

    expect(restored).toBe(true);
    expect(sessions.loadTurns).toHaveBeenCalledTimes(2);
    expect(chat.openSession).toHaveBeenCalledWith(
      's1',
      'm1',
      expect.any(Array),
      null,
      'agent',
      null,
    );
  });

  it('快照过期或两次都为空时清掉失效定位且不抢占首屏', async () => {
    vi.useFakeTimers();
    const { chat, composable, sessions } = createHarness(createProps());
    sessions.loadTurns.mockResolvedValue([]);
    const candidate = {
      agentId: null,
      modelKey: 'm1',
      savedAt: Date.now() - 20_000,
      scopeId: null,
      scopeKind: 'agent',
      sessionId: 'gone',
    };
    globalThis.localStorage.setItem(
      ACTIVE_SESSION_KEY,
      JSON.stringify(candidate),
    );

    const restored = await composable.restoreActiveSession(candidate);

    expect(restored).toBe(false);
    expect(chat.openSession).not.toHaveBeenCalled();
    expect(globalThis.localStorage.getItem(ACTIVE_SESSION_KEY)).toBeNull();
  });

  it('切换会话：流式守卫、同会话跳过、成功回填与失败提示', async () => {
    const { chat, composable, sessions } = createHarness(createProps());
    const session = {
      agentId: 'a1',
      modelKey: 'm1',
      scopeId: null,
      scopeKind: 'agent',
      sessionId: 's1',
    } as AiSessionSummaryItem;

    chat.streaming.value = true;
    await composable.handleSelectSession(session);
    expect(messageMock.warning).toHaveBeenCalled();
    chat.streaming.value = false;

    await composable.handleSelectSession(session);
    expect(chat.openSession).toHaveBeenCalledTimes(1);

    sessions.loadTurns.mockRejectedValueOnce(new Error('load failed'));
    await composable.handleSelectSession({
      ...session,
      sessionId: 's2',
    });
    expect(chat.error.value).toBe('load failed');
  });

  it('删除会话：生成中保护当前会话，删除当前会话后清空本地上下文', async () => {
    const { chat, composable, sessions } = createHarness(createProps());

    chat.streaming.value = true;
    chat.sessionId.value = 's1';
    await composable.handleRemoveSession('s1');
    expect(messageMock.warning).toHaveBeenCalled();
    chat.streaming.value = false;

    sessions.remove.mockResolvedValueOnce(false);
    await composable.handleRemoveSession('s1');
    expect(chat.clear).not.toHaveBeenCalled();

    await composable.handleRemoveSession('s1');
    expect(chat.sessionId.value).toBe('');
    expect(chat.clear).toHaveBeenCalled();
  });

  it('新建会话丢弃当前引用并刷新侧栏；卡片选中可带出开场问题', async () => {
    const { composable, picking, quickSend, sessions } =
      createHarness(createProps());
    picking.value = true;
    await composable.handleNewSession();
    expect(picking.value).toBe(false);
    expect(sessions.refresh).toHaveBeenCalled();

    await composable.handleAgentPicked({
      agentId: 'a1',
      question: '帮我写周报',
    });
    expect(quickSend).toHaveBeenCalledWith('帮我写周报');
  });

  it('作废在途加载：旧请求结果不再落帐', async () => {
    let resolveLoad: (value: never[]) => void = () => {};
    const { chat, composable, sessions } = createHarness(createProps());
    sessions.loadTurns.mockImplementationOnce(
      () =>
        new Promise((resolve) => {
          resolveLoad = resolve;
        }),
    );
    const session = {
      agentId: 'a1',
      modelKey: 'm1',
      scopeId: null,
      scopeKind: 'agent',
      sessionId: 's1',
    } as AiSessionSummaryItem;

    const selecting = composable.handleSelectSession(session);
    composable.invalidateSessionLoad();
    resolveLoad([]);
    await selecting;

    expect(chat.openSession).not.toHaveBeenCalled();
  });
});
