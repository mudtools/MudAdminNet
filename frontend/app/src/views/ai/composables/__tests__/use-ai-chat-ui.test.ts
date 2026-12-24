import type { AiChatCitation } from '@mud/contracts/ai';
import type { AiChatBubble } from '@mud/core/ai';

import { createApp, nextTick, ref } from 'vue';

import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import { useAiChatUi } from '../use-ai-chat-ui';

/** 测试断言用：取值失败立即抛错，替代非空断言的静默放行 */
function must<T>(value: null | T | undefined): T {
  if (value === null || value === undefined) {
    throw new Error('缺少期望的 DOM/对象');
  }
  return value;
}

const mocks = vi.hoisted(() => ({
  confirm: vi.fn(),
  toast: vi.fn(),
}));

vi.mock('@/adapters/mobile-ui', () => ({
  Dialog: { confirm: mocks.confirm },
  showToast: mocks.toast,
}));

type UiFlow = ReturnType<typeof useAiChatUi>;

interface Stubs {
  attachmentsFlow: any;
  chat: any;
  deps: any;
  documentSave: any;
  navigation: any;
  pendingActions: any;
  runtime: any;
  sessions: any;
}

function makeStubs(): Stubs {
  const scroll = vi.fn(async (_force?: boolean) => undefined);
  const removers: Array<() => void> = [];
  const chat = {
    activeModelKey: ref('m1'),
    agentId: ref(null),
    contextUsage: ref(null),
    degradedFrom: ref(''),
    messages: ref<AiChatBubble[]>([]),
    modelKey: ref('m1'),
    pendingAction: ref(null),
    pushActive: ref(false),
    sessionId: ref(null),
    streaming: ref(false),
    abort: vi.fn(),
    clear: vi.fn(async () => undefined),
    editResend: vi.fn(
      async (_messageId: string, _content: string) => undefined,
    ),
    loadContextUsage: vi.fn(async () => undefined),
    preempt: vi.fn(async () => true),
    regenerate: vi.fn(async () => undefined),
    send: vi.fn(async () => true),
    stop: vi.fn(),
  };
  const runtime = {
    configError: ref(''),
    enabled: ref(true),
    loadConfig: vi.fn(async () => undefined),
    refreshQuota: vi.fn(async () => undefined),
    selectAgent: vi.fn(async (_agentId: unknown) => true),
    selectModel: vi.fn(async (modelKey: string) => {
      chat.modelKey.value = modelKey;
      return true;
    }),
  };
  const sessions = { refresh: vi.fn(async () => undefined) };
  const attachmentsFlow = {
    clear: vi.fn(),
    ensureAttachmentConsent: vi.fn(async () => true),
    handleFilesPicked: vi.fn(async (_files: File[]) => undefined),
    ready: ref<any[]>([]),
    rememberSent: vi.fn(),
    toRequestAttachments: vi.fn(() => []),
    uploading: ref(false),
  };
  const navigation = {
    applyKnowledgeScope: vi.fn(async () => undefined),
    invalidateSessionLoad: vi.fn(),
    confirmSelectSession: vi.fn(async (_item: unknown) => false),
    historyOpen: ref(false),
    newSession: vi.fn(),
    removeSession: vi.fn(async (_item: unknown) => false),
  };
  const pendingActions = {
    cancelPending: vi.fn(async () => undefined),
    confirmPending: vi.fn(async () => undefined),
    pendingConfirmLabel: vi.fn(() => ''),
    pendingRows: ref([]),
  };
  const documentSave = {
    canSaveDocument: ref(false),
    openSaveDocument: vi.fn(),
    saveBusy: ref(false),
    saveFormat: ref('docx'),
    saveMarkdown: ref(''),
    saveOpen: ref(false),
    saveTables: ref([]),
    saveTitle: ref(''),
    submitSaveDocument: vi.fn(async () => undefined),
  };
  const deps = {
    composerRef: ref({ field: null, pickFile: vi.fn() }),
    ensureOnline: vi.fn(() => true),
    events: {
      on: vi.fn((_event: string, _handler: (...args: any[]) => void) => {
        const remover = () => {
          removers.push(remover);
        };
        return remover;
      }),
    },
    messageAreaRef: ref({ isNearBottom: () => true, scrollToBottom: scroll }),
    network: { online: true },
    online: ref(true),
    router: { push: vi.fn() },
    session: { hasPermission: () => true },
  };
  return {
    attachmentsFlow,
    chat,
    deps,
    documentSave,
    navigation,
    pendingActions,
    runtime,
    sessions,
  };
}

let app: ReturnType<typeof createApp> | undefined;

function mount(stubs: Stubs, run?: (flow: UiFlow) => unknown) {
  let flow!: UiFlow;
  const root = document.createElement('div');
  document.body.append(root);
  app = createApp({
    setup() {
      flow = useAiChatUi(
        stubs.chat as never,
        stubs.sessions as never,
        stubs.runtime as never,
        stubs.attachmentsFlow as never,
        stubs.pendingActions as never,
        stubs.documentSave as never,
        stubs.navigation as never,
        stubs.deps,
      );
      run?.(flow);
    },
    render: () => null,
  });
  app.mount(root);
  return {
    get: () => flow,
    scroll: stubs.deps.messageAreaRef.value.scrollToBottom,
  };
}

async function flush() {
  await nextTick();
  await Promise.resolve();
}

beforeEach(() => {
  vi.clearAllMocks();
});

afterEach(() => {
  app?.unmount();
  app = undefined;
  document.body.replaceChildren();
});

describe('useAiChatUi', () => {
  it('挂载时先拉配置、再落知识库作用域、然后刷新历史并滚动到底', async () => {
    const stubs = makeStubs();
    const order: string[] = [];
    stubs.runtime.loadConfig.mockImplementation(async () => {
      order.push('loadConfig');
    });
    stubs.navigation.applyKnowledgeScope.mockImplementation(async () => {
      order.push('applyKnowledgeScope');
    });
    stubs.sessions.refresh.mockImplementation(async () => {
      order.push('refresh');
    });
    mount(stubs);
    await vi.waitFor(() => expect(order).toContain('refresh'));
    expect(order).toEqual(['loadConfig', 'applyKnowledgeScope', 'refresh']);
    expect(stubs.deps.messageAreaRef.value.scrollToBottom).toHaveBeenCalledWith(
      true,
    );
  });

  it('离线挂载不拉历史，恢复在线且配置异常时自动重试', async () => {
    const stubs = makeStubs();
    stubs.deps.network.online = false;
    const { get } = mount(stubs);
    await vi.waitFor(() =>
      expect(stubs.runtime.loadConfig).toHaveBeenCalledTimes(1),
    );
    // 离线时仍会尝试落作用域（配置已缓存），但不再发起历史请求
    expect(stubs.sessions.refresh).not.toHaveBeenCalled();

    const resume = stubs.deps.events.on.mock.calls[0][1] as () => void;
    stubs.runtime.configError.value = '网络已断开，请恢复连接后重试。';
    resume();
    await vi.waitFor(() =>
      expect(stubs.runtime.loadConfig).toHaveBeenCalledTimes(2),
    );

    const networkChange = stubs.deps.events.on.mock.calls[1][1] as (
      online: boolean,
    ) => void;
    networkChange(true);
    expect(get().draft.value).toBe('');
    expect(stubs.deps.online.value).toBe(true);
    await vi.waitFor(() =>
      expect(stubs.runtime.loadConfig).toHaveBeenCalledTimes(3),
    );
  });

  it('发送可用性与内容门控', async () => {
    const stubs = makeStubs();
    const { get } = mount(stubs);
    await vi.waitFor(() => expect(stubs.runtime.loadConfig).toHaveBeenCalled());

    expect(get().canSend.value).toBe(false);
    get().draft.value = '   ';
    await flush();
    expect(get().canSend.value).toBe(false);
    get().draft.value = '你好';
    await flush();
    expect(get().canSend.value).toBe(true);

    stubs.chat.streaming.value = true;
    await flush();
    expect(get().canSend.value).toBe(false);
    stubs.chat.streaming.value = false;

    stubs.attachmentsFlow.uploading.value = true;
    await flush();
    expect(get().canSend.value).toBe(false);
    stubs.attachmentsFlow.uploading.value = false;

    stubs.deps.online.value = false;
    await flush();
    expect(get().canSend.value).toBe(false);
    stubs.deps.online.value = true;

    get().draft.value = '';
    stubs.attachmentsFlow.ready.value = [{ id: 'a' }];
    await flush();
    expect(get().canSend.value).toBe(true);

    stubs.runtime.enabled.value = false;
    await flush();
    expect(get().canSend.value).toBe(false);
  });

  it('发送成功后清空输入、缓存已发附件并刷新会话与额度', async () => {
    const stubs = makeStubs();
    stubs.chat.send.mockResolvedValueOnce(true);
    const { get } = mount(stubs);
    await vi.waitFor(() => expect(stubs.runtime.loadConfig).toHaveBeenCalled());
    get().draft.value = '问题';
    await get().handleSend();
    expect(stubs.chat.send).toHaveBeenCalledWith('问题', []);
    expect(get().draft.value).toBe('');
    expect(stubs.attachmentsFlow.rememberSent).toHaveBeenCalled();
    expect(stubs.attachmentsFlow.clear).toHaveBeenCalled();
    expect(stubs.sessions.refresh).toHaveBeenCalled();
    expect(stubs.runtime.refreshQuota).toHaveBeenCalled();
    expect(stubs.deps.messageAreaRef.value.scrollToBottom).toHaveBeenCalledWith(
      true,
    );
  });

  it('首字未产出时还原草稿并再次滚动', async () => {
    const stubs = makeStubs();
    stubs.chat.send.mockResolvedValueOnce(false);
    const { get } = mount(stubs);
    await vi.waitFor(() => expect(stubs.runtime.loadConfig).toHaveBeenCalled());
    get().draft.value = '问题';
    await get().handleSend();
    expect(get().draft.value).toBe('问题');
    expect(stubs.attachmentsFlow.rememberSent).not.toHaveBeenCalled();
    const scroll = stubs.deps.messageAreaRef.value.scrollToBottom;
    expect(
      scroll.mock.calls.filter((call: unknown[]) => call[0] === true).length,
    ).toBeGreaterThan(1);
  });

  it('附件授权被拒绝时不发送且保留草稿', async () => {
    const stubs = makeStubs();
    stubs.attachmentsFlow.toRequestAttachments.mockReturnValueOnce([
      { id: 'a' },
    ]);
    stubs.attachmentsFlow.ensureAttachmentConsent.mockResolvedValueOnce(false);
    const { get } = mount(stubs);
    await vi.waitFor(() => expect(stubs.runtime.loadConfig).toHaveBeenCalled());
    get().draft.value = '带附件';
    await get().handleSend();
    expect(stubs.chat.send).not.toHaveBeenCalled();
    expect(get().draft.value).toBe('带附件');
  });

  it('停止与重新生成走状态机', async () => {
    const stubs = makeStubs();
    const { get } = mount(stubs);
    await vi.waitFor(() => expect(stubs.runtime.loadConfig).toHaveBeenCalled());
    get().stop();
    expect(stubs.chat.stop).toHaveBeenCalled();
    await get().handleRegenerate();
    expect(stubs.chat.regenerate).toHaveBeenCalled();
    expect(stubs.sessions.refresh).toHaveBeenCalled();
  });

  it('编辑重发走状态机并刷新会话', async () => {
    const stubs = makeStubs();
    const { get } = mount(stubs);
    await vi.waitFor(() => expect(stubs.runtime.loadConfig).toHaveBeenCalled());
    await get().handleEditResend('u1', '改写后');
    expect(stubs.chat.editResend).toHaveBeenCalledWith('u1', '改写后');
    expect(stubs.sessions.refresh).toHaveBeenCalled();
  });

  it('清空对话：确认后清空并刷新，取消不动', async () => {
    const stubs = makeStubs();
    mocks.confirm.mockRejectedValueOnce(new Error('取消'));
    const { get } = mount(stubs);
    await vi.waitFor(() => expect(stubs.runtime.loadConfig).toHaveBeenCalled());
    get().draft.value = '未发送草稿';
    await get().handleClearConversation();
    expect(stubs.chat.clear).not.toHaveBeenCalled();

    mocks.confirm.mockResolvedValueOnce(undefined);
    await get().handleClearConversation();
    expect(stubs.navigation.invalidateSessionLoad).toHaveBeenCalled();
    expect(stubs.chat.clear).toHaveBeenCalled();
    expect(get().draft.value).toBe('');
    expect(stubs.sessions.refresh).toHaveBeenCalled();
  });

  it('快捷提问写入草稿后复用发送流程', async () => {
    const stubs = makeStubs();
    const { get } = mount(stubs);
    await vi.waitFor(() => expect(stubs.runtime.loadConfig).toHaveBeenCalled());
    await get().handleQuickSend('推荐问题');
    expect(stubs.chat.send).toHaveBeenCalledWith('推荐问题', []);
    expect(get().draft.value).toBe('');
  });

  it('切换模型：同模型只关弹层，换模型才刷新会话与滚动', async () => {
    const stubs = makeStubs();
    const { get } = mount(stubs);
    await vi.waitFor(() => expect(stubs.sessions.refresh).toHaveBeenCalled());

    const refreshed = stubs.sessions.refresh.mock.calls.length;
    get().modelOpen.value = true;
    get().reasoningToggled.value = { b1: true };
    stubs.runtime.selectModel.mockResolvedValueOnce(true);
    await get().selectModel('m1');
    expect(get().modelOpen.value).toBe(false);
    expect(get().reasoningToggled.value).toEqual({});
    expect(stubs.sessions.refresh.mock.calls.length).toBe(refreshed);

    stubs.runtime.selectModel.mockImplementationOnce(
      async (modelKey: string) => {
        stubs.chat.modelKey.value = modelKey;
        return true;
      },
    );
    get().modelOpen.value = true;
    await get().selectModel('m2');
    expect(stubs.chat.modelKey.value).toBe('m2');
    expect(stubs.sessions.refresh).toHaveBeenCalled();
    expect(stubs.deps.messageAreaRef.value.scrollToBottom).toHaveBeenCalledWith(
      true,
    );
  });

  it('切换智能体成功后重置思考展开并滚动', async () => {
    const stubs = makeStubs();
    const { get } = mount(stubs);
    await vi.waitFor(() => expect(stubs.runtime.loadConfig).toHaveBeenCalled());
    get().reasoningToggled.value = { b1: true };
    await get().selectAgent('agent-2');
    expect(stubs.runtime.selectAgent).toHaveBeenCalledWith('agent-2');
    expect(get().reasoningToggled.value).toEqual({});
  });

  it('思考过程默认跟随流式最后一条，手动切换后以用户选择为准', async () => {
    const stubs = makeStubs();
    const bubbles = [
      { id: 'a1', role: 'assistant', content: '第一段' },
      { id: 'a2', role: 'assistant', content: '第二段' },
    ] as unknown as AiChatBubble[];
    stubs.chat.messages.value = bubbles;
    stubs.chat.streaming.value = true;
    const { get } = mount(stubs);
    await vi.waitFor(() => expect(stubs.runtime.loadConfig).toHaveBeenCalled());
    expect(get().isReasoningOpen(must(bubbles[0]))).toBe(false);
    expect(get().isReasoningOpen(must(bubbles[1]))).toBe(true);
    get().toggleReasoning(must(bubbles[1]));
    expect(get().isReasoningOpen(must(bubbles[1]))).toBe(false);
    get().toggleReasoning(must(bubbles[0]));
    expect(get().isReasoningOpen(must(bubbles[0]))).toBe(true);
  });

  it('复制文本成功提示', async () => {
    vi.spyOn(navigator.clipboard, 'writeText').mockResolvedValueOnce(undefined);
    const stubs = makeStubs();
    const { get } = mount(stubs);
    await vi.waitFor(() => expect(stubs.runtime.loadConfig).toHaveBeenCalled());
    await get().copyText({ content: '回答正文' } as unknown as AiChatBubble);
    expect(mocks.toast).toHaveBeenCalledWith({ message: '已复制' });
  });

  it('引用速读打开弹层，查看来源跳转知识库并关闭弹层', async () => {
    const stubs = makeStubs();
    const { get } = mount(stubs);
    await vi.waitFor(() => expect(stubs.runtime.loadConfig).toHaveBeenCalled());
    const citation: AiChatCitation = {
      chunkId: 'c1',
      documentId: 7,
      fileName: '制度.pdf',
      knowledgeId: 3,
      snippet: '片段',
    } as unknown as AiChatCitation;
    get().openCitation(citation);
    expect(get().citationOpen.value).toBe(true);
    expect(get().activeCitation.value?.chunkId).toBe('c1');
    get().openCitationSource(citation);
    expect(get().citationOpen.value).toBe(false);
    expect(stubs.deps.router.push).toHaveBeenCalledWith({
      name: 'knowledge',
      query: { documentId: '7', knowledgeId: '3' },
    });
  });

  it('用量入口打开弹层并加载上下文用量', async () => {
    const stubs = makeStubs();
    const { get } = mount(stubs);
    await vi.waitFor(() => expect(stubs.runtime.loadConfig).toHaveBeenCalled());
    get().openUsage();
    expect(get().usageOpen.value).toBe(true);
    expect(stubs.chat.loadContextUsage).toHaveBeenCalled();
  });

  it('选择文件先过在线门控，再交给输入区', async () => {
    const stubs = makeStubs();
    const { get } = mount(stubs);
    await vi.waitFor(() => expect(stubs.runtime.loadConfig).toHaveBeenCalled());
    stubs.deps.ensureOnline.mockReturnValueOnce(false);
    get().pickFile();
    expect(stubs.deps.composerRef.value.pickFile).not.toHaveBeenCalled();
    stubs.deps.ensureOnline.mockReturnValueOnce(true);
    get().pickFile();
    expect(stubs.deps.composerRef.value.pickFile).toHaveBeenCalled();
  });

  it('输入框高度按内容自适应且不超过上限', async () => {
    const stubs = makeStubs();
    const field = document.createElement('textarea');
    stubs.deps.composerRef.value = { field, pickFile: vi.fn() };
    const { get } = mount(stubs);
    await vi.waitFor(() => expect(stubs.runtime.loadConfig).toHaveBeenCalled());
    get().resizeComposer();
    expect(field.style.height).toBe(`${Math.min(field.scrollHeight, 120)}px`);
  });

  it('卸载时停止在途流并解绑全局事件', async () => {
    const stubs = makeStubs();
    const unmounted = vi.fn();
    stubs.deps.events.on.mockImplementation(() => unmounted);
    mount(stubs);
    await vi.waitFor(() => expect(stubs.runtime.loadConfig).toHaveBeenCalled());
    app?.unmount();
    app = undefined;
    expect(stubs.chat.abort).toHaveBeenCalled();
    expect(unmounted).toHaveBeenCalledTimes(2);
  });

  it('生成中提交纠偏：走状态机且不新建轮次', async () => {
    const stubs = makeStubs();
    stubs.chat.streaming.value = true;
    stubs.chat.pushActive.value = true;
    const { get } = mount(stubs);
    await vi.waitFor(() => expect(stubs.runtime.loadConfig).toHaveBeenCalled());
    get().draft.value = '  方向改成按月汇总  ';
    await get().handleSend();
    expect(stubs.chat.preempt).toHaveBeenCalledWith('方向改成按月汇总');
    expect(get().draft.value).toBe('');
    expect(stubs.chat.send).not.toHaveBeenCalled();
  });

  it('纠偏被拒时保留草稿', async () => {
    const stubs = makeStubs();
    stubs.chat.streaming.value = true;
    stubs.chat.pushActive.value = true;
    stubs.chat.preempt.mockResolvedValueOnce(false);
    const { get } = mount(stubs);
    await vi.waitFor(() => expect(stubs.runtime.loadConfig).toHaveBeenCalled());
    get().draft.value = '再补一句';
    await get().handleSend();
    expect(get().draft.value).toBe('再补一句');
  });
});
