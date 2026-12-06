import { createApp, nextTick } from 'vue';

import AiChatView from '@/views/ai/AiChatView.vue';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

const mocks = vi.hoisted(() => ({
  add: vi.fn(),
  config: vi.fn(),
  confirm: vi.fn(),
  loadTurns: vi.fn(),
  openSession: vi.fn(),
  refresh: vi.fn(),
  remove: vi.fn(),
  send: vi.fn(),
  stop: vi.fn(),
  switchAgent: vi.fn(),
  toast: vi.fn(),
}));

const chat = vi.hoisted(() => ({ current: null as unknown }));
const sessionStore = vi.hoisted(() => ({ current: null as unknown }));
const attachmentStore = vi.hoisted(() => ({ current: null as unknown }));
const mocked = vi.hoisted(() => ({ toRequestAttachments: vi.fn() }));

/**
 * 状态机桩：只暴露视图用到的字段，便于断言视图契约而不触达 SSE。
 * 用 `hoisted.current` 承载 ref，避免 vi.mock 工厂与顶层变量提升顺序冲突。
 */
vi.mock('@mud/core/ai', async () => {
  const { ref } = await import('vue');
  const chatState = {
    agentId: ref<null | number | string>(null),
    clear: vi.fn(),
    error: ref(''),
    messages: ref<
      { content: string; id: string; role: 'assistant' | 'user' }[]
    >([]),
    modelKey: ref('m1'),
    newSession: vi.fn(),
    notice: ref(''),
    openSession: mocks.openSession,
    recommendedQuestions: ref<string[]>([]),
    regenerate: vi.fn(),
    send: mocks.send,
    sessionId: ref(''),
    setAgent: vi.fn((value: null | number | string) => {
      chatState.agentId.value = value;
    }),
    setModel: vi.fn(),
    stop: mocks.stop,
    streaming: ref(false),
    switchAgent: mocks.switchAgent,
  };
  const sessionsState = {
    error: ref(''),
    hasMore: ref(false),
    loadMore: vi.fn(),
    loading: ref(false),
    loadTurns: mocks.loadTurns,
    refresh: mocks.refresh,
    remove: mocks.remove,
    sessions: ref<{ sessionId: string; title: string; turnCount: number }[]>(
      [],
    ),
    total: ref(0),
  };
  const attachmentsState = {
    add: mocks.add,
    clear: vi.fn(),
    items: ref<
      { kind: 'image' | 'text'; name: string; status: string; uid: string }[]
    >([]),
    ready: ref([]),
    remove: vi.fn(),
    retry: vi.fn(),
    toRequestAttachments: mocked.toRequestAttachments,
    uploading: ref(false),
  };
  chat.current = chatState;
  sessionStore.current = sessionsState;
  attachmentStore.current = attachmentsState;
  return {
    createAiApi: () => ({ config: mocks.config, grantConsent: vi.fn() }),
    useAiAttachments: () => attachmentsState,
    useAiChat: () => chatState,
    useAiSessions: () => sessionsState,
  };
});

vi.mock('@/adapters/mobile-ui', async () => {
  const { defineComponent, h } = await import('vue');
  const Slot = defineComponent({
    props: ['modelValue'],
    setup(_, { slots }) {
      return () => h('div', slots.default?.());
    },
  });
  const Button = defineComponent({
    props: ['disabled'],
    emits: ['click'],
    setup(props, { emit, slots }) {
      return () =>
        h(
          'button',
          {
            disabled: props.disabled,
            onClick: () => emit('click'),
          },
          slots.default?.(),
        );
    },
  });
  // Vant Field 用 textarea 渲染输入：桩必须保留可输入元素，否则测不到草稿回填
  const Field = defineComponent({
    props: ['disabled', 'modelValue'],
    emits: ['update:modelValue'],
    setup(props, { emit }) {
      return () =>
        h('textarea', {
          disabled: props.disabled,
          onInput: (event: Event) =>
            emit(
              'update:modelValue',
              (event.target as HTMLTextAreaElement).value,
            ),
          value: props.modelValue as string,
        });
    },
  });
  return {
    Button,
    Dialog: { confirm: mocks.confirm },
    Empty: Slot,
    Field,
    Icon: Slot,
    Popup: Slot,
    showToast: mocks.toast,
  };
});

vi.mock('@/components/PageHeader.vue', async () => {
  const { defineComponent } = await import('vue');
  return { default: defineComponent({ render: () => null }) };
});

vi.mock('@/utils/inject', () => ({
  useAppEventBus: () => ({
    emit: () => undefined,
    off: () => undefined,
    on: () => () => undefined,
  }),
  useNetwork: () => ({ online: true }),
  useRuntime: () => ({
    clientId: 'mud-app-2026',
    handleUnauthorized: () => undefined,
    http: {},
    session: { accessToken: 'token' },
  }),
}));

function config(enabled: boolean, agents: unknown[] = [], extra = {}) {
  return {
    agents,
    attachmentEnabled: false,
    defaultAgentId: null,
    defaultModelKey: 'm1',
    enabled,
    models: [
      {
        displayName: '模型',
        isDefault: true,
        modelKey: 'm1',
        supportsVision: true,
      },
    ],
    tools: [],
    ...extra,
  };
}

const mounted: ReturnType<typeof createApp>[] = [];

function mountView() {
  const root = document.createElement('div');
  document.body.append(root);
  const app = createApp(AiChatView);
  app.mount(root);
  mounted.push(app);
  return root;
}

type ChatStub = {
  agentId: { value: null | number | string };
  error: { value: string };
  messages: { value: { content: string; id: string; role: string }[] };
  notice: { value: string };
  recommendedQuestions: { value: string[] };
  sessionId: { value: string };
  streaming: { value: boolean };
};
type SessionsStub = {
  hasMore: { value: boolean };
  loading: { value: boolean };
  sessions: {
    value: {
      modelKey: string;
      scopeId?: null | number | string;
      scopeKind?: null | string;
      sessionId: string;
      title: string;
      turnCount: number;
    }[];
  };
};
type AttachmentsStub = {
  items: {
    value: {
      kind: 'image' | 'text';
      name: string;
      status: string;
      uid: string;
    }[];
  };
  uploading: { value: boolean };
};

beforeEach(() => {
  vi.resetAllMocks();
  const chatState = chat.current as ChatStub;
  const sessionsState = sessionStore.current as SessionsStub;
  const attachmentsState = attachmentStore.current as AttachmentsStub;
  chatState.messages.value = [];
  chatState.streaming.value = false;
  chatState.notice.value = '';
  chatState.error.value = '';
  chatState.recommendedQuestions.value = [];
  chatState.agentId.value = null;
  chatState.sessionId.value = '';
  sessionsState.sessions.value = [];
  sessionsState.hasMore.value = false;
  sessionsState.loading.value = false;
  attachmentsState.items.value = [];
  attachmentsState.uploading.value = false;
  mocked.toRequestAttachments.mockReturnValue([]);
});

afterEach(() => {
  for (const app of mounted.splice(0)) app.unmount();
  document.body.replaceChildren();
});

describe('APP AI 对话页', () => {
  it('AI 未启用时展示引导态而不是空白对话区', async () => {
    mocks.config.mockResolvedValue(config(false));
    const root = mountView();

    await vi.waitFor(() => expect(root.textContent).toContain('AI 模型配置'));
    expect(root.querySelector('.ai-composer')).toBeNull();
  });

  it('发送成功后清空输入，失败则还原草稿', async () => {
    mocks.config.mockResolvedValue(config(true));
    mocks.send.mockResolvedValueOnce(true).mockResolvedValueOnce(false);
    const root = mountView();
    await vi.waitFor(() =>
      expect(root.querySelector('textarea')).not.toBeNull(),
    );

    const input = root.querySelector('textarea') as HTMLTextAreaElement;
    input.value = '你好';
    input.dispatchEvent(new Event('input'));
    await nextTick();
    root.querySelector<HTMLButtonElement>('.ai-composer__btn')?.click();
    await vi.waitFor(() => expect(mocks.send).toHaveBeenCalledWith('你好', []));
    await nextTick();
    expect((root.querySelector('textarea') as HTMLTextAreaElement).value).toBe(
      '',
    );

    input.value = '再问一次';
    input.dispatchEvent(new Event('input'));
    await nextTick();
    root.querySelector<HTMLButtonElement>('.ai-composer__btn')?.click();
    await vi.waitFor(() => expect(mocks.send).toHaveBeenCalledTimes(2));
    await nextTick();
    expect((root.querySelector('textarea') as HTMLTextAreaElement).value).toBe(
      '再问一次',
    );
  });

  it('流式中展示停止按钮并调用 stop', async () => {
    mocks.config.mockResolvedValue(config(true));
    (chat.current as ChatStub).streaming.value = true;
    const root = mountView();
    await vi.waitFor(() => expect(root.textContent).toContain('停止'));

    root.querySelector<HTMLButtonElement>('.ai-composer__btn')?.click();
    expect(mocks.stop).toHaveBeenCalled();
  });

  it('多智能体时展示切换标签，确认后调用 switchAgent', async () => {
    mocks.config.mockResolvedValue(
      config(true, [
        { agentId: '1', basic: {}, description: '', name: '知识助手' },
        { agentId: '2', basic: {}, description: '', name: '流程助手' },
      ]),
    );
    mocks.confirm.mockResolvedValue(true);
    const root = mountView();
    await vi.waitFor(() =>
      expect(root.querySelectorAll('.ai-agent-chip')).toHaveLength(2),
    );

    root.querySelectorAll<HTMLButtonElement>('.ai-agent-chip')[1]?.click();
    await vi.waitFor(() => expect(mocks.switchAgent).toHaveBeenCalledWith('2'));
  });

  it('历史会话可打开并回填消息', async () => {
    mocks.config.mockResolvedValue(config(true));
    (sessionStore.current as SessionsStub).sessions.value = [
      { modelKey: 'm1', sessionId: 's1', title: '上次的问题', turnCount: 3 },
    ];
    mocks.loadTurns.mockResolvedValue([
      { id: 'history-1', role: 'user', content: '旧问题' },
    ]);
    const root = mountView();
    await vi.waitFor(() =>
      expect(root.querySelector('.ai-toolbar')).not.toBeNull(),
    );

    root.querySelectorAll<HTMLButtonElement>('.ai-toolbar__btn')[0]?.click();
    await vi.waitFor(() => expect(mocks.refresh).toHaveBeenCalled());
    await nextTick();
    root.querySelector<HTMLElement>('.ai-history__item')?.click();

    await vi.waitFor(() =>
      expect(mocks.openSession).toHaveBeenCalledWith(
        's1',
        'm1',
        [{ id: 'history-1', role: 'user', content: '旧问题' }],
        undefined,
        undefined,
        undefined,
      ),
    );
  });

  it('知识库作用域的历史会话应恢复作用域', async () => {
    mocks.config.mockResolvedValue(config(true));
    (sessionStore.current as SessionsStub).sessions.value = [
      {
        modelKey: 'm1',
        scopeId: '77',
        scopeKind: 'knowledge',
        sessionId: 's2',
        title: '库内问答',
        turnCount: 1,
      },
    ];
    mocks.loadTurns.mockResolvedValue([
      { id: 'history-2', role: 'user', content: '本库问题' },
    ]);
    const root = mountView();
    await vi.waitFor(() =>
      expect(root.querySelector('.ai-toolbar')).not.toBeNull(),
    );

    root.querySelectorAll<HTMLButtonElement>('.ai-toolbar__btn')[0]?.click();
    await vi.waitFor(() => expect(mocks.refresh).toHaveBeenCalled());
    await nextTick();
    root.querySelector<HTMLElement>('.ai-history__item')?.click();

    await vi.waitFor(() =>
      expect(mocks.openSession).toHaveBeenCalledWith(
        's2',
        'm1',
        [{ id: 'history-2', role: 'user', content: '本库问题' }],
        undefined,
        'knowledge',
        '77',
      ),
    );
  });

  it('附件开启时选文件走上传通道，发送携带附件', async () => {
    mocks.config.mockResolvedValue(
      config(true, [], { attachmentEnabled: true }),
    );
    mocks.add.mockResolvedValue(true);
    const attachment = {
      kind: 'text',
      ossId: '1',
      name: '报告.docx',
      mimeType: null,
    };
    mocked.toRequestAttachments.mockReturnValue([attachment]);
    mocks.send.mockResolvedValue(true);
    const root = mountView();
    await vi.waitFor(() =>
      expect(root.querySelector('.ai-composer')).not.toBeNull(),
    );

    const fileInput = root.querySelector<HTMLInputElement>('.ai-file-input');
    const file = new File(['x'], '报告.docx', {
      type: 'application/vnd.openxmlformats-officedocument.wordprocessingml.document',
    });
    Object.defineProperty(fileInput as HTMLInputElement, 'files', {
      configurable: true,
      value: [file],
    });
    fileInput?.dispatchEvent(new Event('change'));

    await vi.waitFor(() => expect(mocks.add).toHaveBeenCalledWith(file, 5));

    // 发送按钮的可用性同时取决于草稿与已就绪附件：这里补一句文本
    const input = root.querySelector('textarea') as HTMLTextAreaElement;
    input.value = '看看这个文件';
    input.dispatchEvent(new Event('input'));
    await nextTick();
    root.querySelector<HTMLButtonElement>('.ai-composer__btn')?.click();
    await vi.waitFor(() =>
      expect(mocks.send).toHaveBeenCalledWith('看看这个文件', [attachment]),
    );
  });
});
