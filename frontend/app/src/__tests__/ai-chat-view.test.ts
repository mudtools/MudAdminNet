import type { ID } from '@mud/contracts';

import { createApp, nextTick } from 'vue';

import AiChatView from '@/views/ai/AiChatView.vue';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

/** 测试断言用：取值失败立即抛错，替代非空断言的静默放行 */
function must<T>(value: null | T | undefined): T {
  if (value === null || value === undefined) {
    throw new Error('缺少期望的 DOM/对象');
  }
  return value;
}

const mocks = vi.hoisted(() => ({
  add: vi.fn(),
  cancelPendingAction: vi.fn(),
  clearTurnFeedback: vi.fn(),
  config: vi.fn(),
  confirm: vi.fn(),
  confirmPendingAction: vi.fn(),
  generateDocument: vi.fn(),
  loadContextUsage: vi.fn(),
  loadTurns: vi.fn(),
  myQuota: vi.fn(),
  openSession: vi.fn(),
  push: vi.fn(),
  refresh: vi.fn(),
  remember: vi.fn(),
  remove: vi.fn(),
  send: vi.fn(),
  setTurnFeedback: vi.fn(),
  stop: vi.fn(),
  switchAgent: vi.fn(),
  switchModel: vi.fn(),
  switchScope: vi.fn(),
  toast: vi.fn(),
}));

const routeQuery = vi.hoisted(() => ({
  current: {} as Record<string, string>,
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
  const actual =
    await vi.importActual<typeof import('@mud/core/ai')>('@mud/core/ai');
  const { ref } = await import('vue');
  const chatState = {
    activeModelKey: ref('m1'),
    agentId: ref<ID | null>(null),
    cancelPendingAction: mocks.cancelPendingAction,
    clear: vi.fn(),
    confirmPendingAction: mocks.confirmPendingAction,
    contextUsage: ref<null | Record<string, unknown>>(null),
    degradedFrom: ref(''),
    error: ref(''),
    knowledgeBaseId: ref<ID | null>(null),
    loadContextUsage: mocks.loadContextUsage,
    messages: ref<
      {
        attachments?: { kind: string; name?: string; ossId: string }[];
        citations?: unknown[];
        content: string;
        feedback?: {
          comment?: null | string;
          rating: string;
          reasonTags?: unknown[];
        };
        id: string;
        reasoning?: string;
        role: 'assistant' | 'user';
        seq?: number;
      }[]
    >([]),
    modelKey: ref('m1'),
    newSession: vi.fn(),
    abort: vi.fn(),
    notice: ref(''),
    phases: ref<string[]>([]),
    openSession: mocks.openSession,
    pendingAction: ref<null | Record<string, unknown>>(null),
    pendingActionBusy: ref(false),
    preempt: vi.fn(async () => true),
    pushActive: ref(false),
    recommendedQuestions: ref<string[]>([]),
    regenerate: vi.fn(),
    send: mocks.send,
    sessionId: ref(''),
    setAgent: vi.fn((value: ID | null) => {
      chatState.agentId.value = value;
    }),
    setModel: vi.fn(),
    stop: mocks.stop,
    streaming: ref(false),
    switchAgent: (value: ID | null) => {
      mocks.switchAgent(value);
      chatState.agentId.value = value;
    },
    switchModel: mocks.switchModel,
    switchScope: mocks.switchScope,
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
      {
        kind: 'image' | 'text';
        name: string;
        ossId?: string;
        status: string;
        uid: string;
        url?: string;
      }[]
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
    ...actual,
    createAiApi: () => ({
      clearTurnFeedback: mocks.clearTurnFeedback,
      config: mocks.config,
      generateDocument: mocks.generateDocument,
      setTurnFeedback: mocks.setTurnFeedback,
      myQuota: mocks.myQuota,
      grantConsent: vi.fn(),
      upload: vi.fn(),
    }),
    deriveDocumentTitle: (content: string) =>
      content.split('\n')[0]?.slice(0, 30) || 'AI 生成文档',
    selectVisibleSessions: (items: unknown[]) => items,
    useAiAttachments: () => attachmentsState,
    useAiChat: () => chatState,
    useAiSessions: () => sessionsState,
    useSentAttachmentUrls: () => ({
      clear: vi.fn(),
      remember: mocks.remember,
      urlOf: (ossId: string) =>
        ossId === 'img-1' ? 'https://a.com/1.png' : undefined,
      urls: ref({}),
    }),
  };
});

vi.mock('@/adapters/mobile-ui', async () => {
  const { defineComponent, h } = await import('vue');
  // 弹层只在 show 为真时渲染内容，避免所有 Sheet 同时出现在 DOM 里
  const Popup = defineComponent({
    props: ['modelValue', 'show'],
    setup(props, { slots }) {
      return () => (props.show ? h('div', slots.default?.()) : null);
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
    Empty: Popup,
    Field,
    Icon: Popup,
    Popup,
    showImagePreview: vi.fn(),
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
  useSession: () => ({ hasPermission: () => true }),
}));

vi.mock('vue-router', () => ({
  useRoute: () => ({ query: routeQuery.current }),
  useRouter: () => ({ push: mocks.push }),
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
  activeModelKey: { value: string };
  agentId: { value: ID | null };
  contextUsage: { value: null | Record<string, unknown> };
  degradedFrom: { value: string };
  error: { value: string };
  knowledgeBaseId: { value: ID | null };
  messages: {
    value: {
      attachments?: { kind: string; name?: string; ossId: string }[];
      citations?: unknown[];
      content: string;
      feedback?: {
        comment?: null | string;
        rating: string;
        reasonTags?: unknown[];
      };
      id: string;
      reasoning?: string;
      role: string;
      seq?: number;
    }[];
  };
  modelKey: { value: string };
  notice: { value: string };
  pendingAction: { value: null | Record<string, unknown> };
  pendingActionBusy: { value: boolean };
  phases: { value: string[] };
  recommendedQuestions: { value: string[] };
  sessionId: { value: string };
  streaming: { value: boolean };
};
type SessionsStub = {
  hasMore: { value: boolean };
  loading: { value: boolean };
  sessions: {
    value: {
      agentId?: ID | null;
      modelKey: string;
      scopeId?: ID | null;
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
      ossId?: string;
      status: string;
      uid: string;
      url?: string;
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
  chatState.phases.value = [];
  chatState.recommendedQuestions.value = [];
  chatState.agentId.value = null;
  chatState.sessionId.value = '';
  chatState.pendingAction.value = null;
  chatState.pendingActionBusy.value = false;
  chatState.contextUsage.value = null;
  chatState.degradedFrom.value = '';
  chatState.activeModelKey.value = 'm1';
  chatState.knowledgeBaseId.value = null;
  sessionsState.sessions.value = [];
  sessionsState.hasMore.value = false;
  sessionsState.loading.value = false;
  attachmentsState.items.value = [];
  attachmentsState.uploading.value = false;
  mocked.toRequestAttachments.mockReturnValue([]);
  // 默认无 query；库作用域测试按需注入
  routeQuery.current = {};
  // 切换作用域要真的改 ref，视图的标题与历史过滤都依赖它
  mocks.switchScope.mockImplementation((id: ID | null) => {
    chatState.knowledgeBaseId.value = id;
  });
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

  it('展示今日额度提示，发送后按新用量刷新', async () => {
    mocks.config.mockResolvedValue(config(true));
    mocks.myQuota
      .mockResolvedValueOnce({
        callLimit: 10,
        modelKey: 'm1',
        remainingCalls: 4,
        remainingTokens: 300,
        source: 'user_specific',
        tokenLimit: 1000,
        usedCalls: 6,
        usedTokens: 700,
      })
      .mockResolvedValueOnce({
        callLimit: 10,
        modelKey: 'm1',
        remainingCalls: 3,
        remainingTokens: 200,
        source: 'user_specific',
        tokenLimit: 1000,
        usedCalls: 7,
        usedTokens: 800,
      });
    mocks.send.mockResolvedValue(true);
    const root = mountView();
    await vi.waitFor(() =>
      expect(root.querySelector('.ai-quota')?.textContent).toContain(
        '今日剩余 4 次 / 300 token',
      ),
    );

    const input = root.querySelector('textarea') as HTMLTextAreaElement;
    input.value = '你好';
    input.dispatchEvent(new Event('input'));
    await nextTick();
    root.querySelector<HTMLButtonElement>('.ai-composer__btn')?.click();
    await vi.waitFor(() =>
      expect(root.querySelector('.ai-quota')?.textContent).toContain(
        '今日剩余 3 次 / 200 token',
      ),
    );
    expect(mocks.myQuota).toHaveBeenCalledWith('m1');
  });

  it('流式中展示停止按钮并调用 stop', async () => {
    mocks.config.mockResolvedValue(config(true));
    (chat.current as ChatStub).streaming.value = true;
    const root = mountView();
    await vi.waitFor(() => expect(root.textContent).toContain('停止'));

    root.querySelector<HTMLButtonElement>('.ai-composer__btn')?.click();
    expect(mocks.stop).toHaveBeenCalled();
  });

  it('多智能体时改用选择器入口，确认后调用 switchAgent', async () => {
    mocks.config.mockResolvedValue(
      config(true, [
        { agentId: '1', basic: {}, description: '', name: '知识助手' },
        { agentId: '2', basic: {}, description: '', name: '流程助手' },
      ]),
    );
    mocks.confirm.mockResolvedValue(true);
    const root = mountView();
    await vi.waitFor(() =>
      expect(root.querySelector('.ai-toolbar__agent')).not.toBeNull(),
    );

    root.querySelector('.ai-toolbar__agent')?.dispatchEvent(new Event('click'));
    await vi.waitFor(() =>
      expect(root.querySelectorAll('.ai-agent-option')).toHaveLength(2),
    );

    root.querySelectorAll<HTMLButtonElement>('.ai-agent-option')[1]?.click();
    await vi.waitFor(() => expect(mocks.switchAgent).toHaveBeenCalledWith('2'));
    await vi.waitFor(() =>
      expect(root.querySelectorAll('.ai-agent-option')).toHaveLength(0),
    );
  });

  it('从知识库「就本库提问」进入时切到库作用域并展示库标题', async () => {
    routeQuery.current = { knowledgeId: 'k1', knowledgeName: '制度知识库' };
    mocks.config.mockResolvedValue(
      config(true, [
        { agentId: '1', basic: {}, description: '', name: '知识助手' },
        { agentId: '2', basic: {}, description: '', name: '流程助手' },
      ]),
    );
    const root = mountView();

    await vi.waitFor(() =>
      expect(mocks.switchScope).toHaveBeenCalledWith('k1'),
    );
    await vi.waitFor(() =>
      expect(root.textContent).toContain('知识库 · 制度知识库'),
    );
    // 库作用域下不展示智能体切换：两个作用域同时存在会被服务端拒绝
    expect(root.querySelectorAll('.ai-toolbar__agent')).toHaveLength(0);
    expect(root.textContent).toContain('回答会优先引用「制度知识库」');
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
    expect(mocks.loadContextUsage).toHaveBeenCalled();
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
    // 发送成功后缓存附件 URL，供气泡缩略图使用
    expect(mocks.remember).toHaveBeenCalled();
  });

  it('文档提案可取消', async () => {
    mocks.config.mockResolvedValue(config(true));
    (chat.current as ChatStub).pendingAction.value = {
      format: 'xlsx',
      id: 'a2',
      summary: '将表格整理为工作簿',
      title: '生成表格',
    };
    mocks.cancelPendingAction.mockResolvedValue(undefined);
    const root = mountView();
    await vi.waitFor(() =>
      expect(root.querySelector('.ai-pending')).not.toBeNull(),
    );

    root.querySelectorAll<HTMLButtonElement>('.ai-pending__btn')[1]?.click();
    await vi.waitFor(() =>
      expect(mocks.cancelPendingAction).toHaveBeenCalled(),
    );
    expect(mocks.toast).toHaveBeenCalledWith({ message: '已取消生成' });
  });

  it('引用可回跳知识库并携带定位参数', async () => {
    mocks.config.mockResolvedValue(config(true));
    (chat.current as ChatStub).messages.value = [
      {
        citations: [
          {
            chunkId: 'c1',
            chunkNo: 2,
            documentId: '9',
            fileName: '员工手册.pdf',
            knowledgeId: '77',
            knowledgeName: '制度库',
            snippet: '年假天数如下…',
          },
        ],
        content: '参考《员工手册》',
        id: 'm-4',
        role: 'assistant',
      },
    ];
    const root = mountView();
    await vi.waitFor(() =>
      expect(root.querySelector('.ai-citation')).not.toBeNull(),
    );

    root.querySelector<HTMLButtonElement>('.ai-citation')?.click();
    await vi.waitFor(() =>
      expect(root.querySelector('.ai-citation-detail')).not.toBeNull(),
    );
    // 操作区依次是打开原文 / 查看原文 / 复制片段，按文案定位而非顺序
    const viewSource = [
      ...root.querySelectorAll<HTMLButtonElement>('.ai-citation-detail__copy'),
    ].find((btn) => btn.textContent?.includes('查看原文'));
    must(viewSource).click();

    await vi.waitFor(() =>
      expect(mocks.push).toHaveBeenCalledWith({
        name: 'knowledge',
        query: { documentId: '9', knowledgeId: '77' },
      }),
    );
  });

  it('助手回答渲染 Markdown 表格与代码块', async () => {
    mocks.config.mockResolvedValue(config(true));
    (chat.current as ChatStub).messages.value = [
      {
        content:
          '## 结论\n\n| A | B |\n| --- | --- |\n| 1 | 2 |\n\n```ts\nconst a = 1;\n```',
        id: 'm-1',
        role: 'assistant',
      },
    ];
    const root = mountView();

    await vi.waitFor(
      () => expect(root.querySelector('.ai-bubble__body table')).not.toBeNull(),
      { timeout: 5000 },
    );
    expect(root.querySelector('.ai-bubble__body')?.textContent).toContain(
      '结论',
    );
    expect(root.querySelector('.ai-bubble__body pre')).not.toBeNull();
  });

  it('用户气泡回显图片附件缩略图与文件卡片', async () => {
    mocks.config.mockResolvedValue(config(true));
    (chat.current as ChatStub).messages.value = [
      {
        attachments: [
          { kind: 'image', name: '截图.png', ossId: 'img-1' },
          { kind: 'text', name: '报告.docx', ossId: 'doc-1' },
        ],
        content: '看看这些',
        id: 'u-1',
        role: 'user',
      },
    ];
    const root = mountView();

    await vi.waitFor(() =>
      expect(root.querySelector('.ai-bubble__image img')).not.toBeNull(),
    );
    expect(root.querySelector('.ai-bubble__file')?.textContent).toContain(
      '报告.docx',
    );
  });

  it('文档提案可确认并跳转生成的文档', async () => {
    mocks.config.mockResolvedValue(config(true));
    (chat.current as ChatStub).pendingAction.value = {
      format: 'docx',
      id: 'a1',
      summary: '将本轮回答整理为周报',
      title: '生成周报',
    };
    mocks.confirmPendingAction.mockResolvedValue({
      billCode: '9',
      message: '文档已生成',
      success: true,
    });
    mocks.confirm.mockResolvedValue(true);
    const root = mountView();
    await vi.waitFor(() =>
      expect(root.querySelector('.ai-pending')).not.toBeNull(),
    );

    root.querySelector<HTMLButtonElement>('.ai-pending__btn')?.click();
    await vi.waitFor(() =>
      expect(mocks.confirmPendingAction).toHaveBeenCalled(),
    );
    await vi.waitFor(() =>
      expect(mocks.push).toHaveBeenCalledWith('/documents/9'),
    );
  });

  it('发起流程提案展示原话对照行并确认后提示结果', async () => {
    mocks.config.mockResolvedValue(config(true));
    (chat.current as ChatStub).pendingAction.value = {
      actionKind: 'workflow_start',
      detailsJson: JSON.stringify({
        flowCode: 'expense',
        flowName: '费用报销',
        sponsorName: '张三',
        variableSources: [{ field: 'amount', quote: '一百二十八块五' }],
        variables: { amount: 128.5, reason: '差旅' },
      }),
      format: '',
      id: 'a2',
      summary: '将在「费用报销」发起流程（发起人 张三），确认后立即提交',
      title: '发起费用报销',
    };
    mocks.confirmPendingAction.mockResolvedValue({
      billCode: null,
      message: '流程已发起',
      success: true,
    });
    const root = mountView();
    await vi.waitFor(() =>
      expect(root.querySelector('.ai-pending__rows')).not.toBeNull(),
    );
    expect(root.querySelector('.ai-pending')?.textContent).toContain(
      '“一百二十八块五”→128.5',
    );
    const confirmBtn =
      root.querySelectorAll<HTMLButtonElement>('.ai-pending__btn')[0];
    expect(confirmBtn?.textContent?.trim()).toBe('确认发起');

    confirmBtn?.click();
    await vi.waitFor(() =>
      expect(mocks.toast).toHaveBeenCalledWith({
        message: '流程已发起',
        type: 'success',
      }),
    );
  });

  it('审批提案展示动作要素并确认后提示结果', async () => {
    mocks.config.mockResolvedValue(config(true));
    (chat.current as ChatStub).pendingAction.value = {
      actionKind: 'workflow_complete',
      detailsJson: JSON.stringify({
        action: 'REJECT',
        actionLabel: '退回',
        businessTitle: '张三的请假',
        comment: '退回重填',
        flowName: '请假流程',
        targetNode: '部门主管',
      }),
      format: '',
      id: 'a3',
      summary: '将退回来办「张三的请假」，确认后立即提交',
      title: '退回来办',
    };
    mocks.confirmPendingAction.mockResolvedValue({
      billCode: null,
      message: '待办已办理',
      success: true,
    });
    const root = mountView();
    await vi.waitFor(() =>
      expect(root.querySelector('.ai-pending__rows')).not.toBeNull(),
    );
    const text = root.querySelector('.ai-pending')?.textContent ?? '';
    expect(text).toContain('退回重填');
    expect(text).toContain('部门主管');
    const confirmBtn =
      root.querySelectorAll<HTMLButtonElement>('.ai-pending__btn')[0];
    expect(confirmBtn?.textContent?.trim()).toBe('确认办理');

    confirmBtn?.click();
    await vi.waitFor(() =>
      expect(mocks.toast).toHaveBeenCalledWith({
        message: '待办已办理',
        type: 'success',
      }),
    );
  });

  it('保存为文档走文档生成接口', async () => {
    mocks.config.mockResolvedValue(config(true));
    (chat.current as ChatStub).messages.value = [
      {
        content: '# 经营分析\n\n| 指标 | 数值 |\n| --- | --- |\n| 收入 | 10 |',
        id: 'm-2',
        role: 'assistant',
        seq: 1,
      },
    ];
    mocks.generateDocument.mockResolvedValue(12);
    mocks.confirm.mockResolvedValue(true);
    const root = mountView();
    await vi.waitFor(() =>
      expect(root.querySelector('[aria-label="更多操作"]')).not.toBeNull(),
    );
    root.querySelector<HTMLButtonElement>('[aria-label="更多操作"]')?.click();
    await vi.waitFor(() =>
      expect(root.querySelector('.ai-menu')).not.toBeNull(),
    );
    const saveEntry = [
      ...root.querySelectorAll<HTMLButtonElement>('.ai-menu__item'),
    ].find((item) => item.textContent?.trim() === '存为文档');
    expect(saveEntry).not.toBeNull();
    saveEntry?.click();
    await vi.waitFor(() =>
      expect(root.querySelector('.ai-save__submit')).not.toBeNull(),
    );
    root.querySelector<HTMLButtonElement>('.ai-save__submit')?.click();

    await vi.waitFor(() => expect(mocks.generateDocument).toHaveBeenCalled());
    const payload = mocks.generateDocument.mock.calls[0]?.[0] as {
      format: string;
      markdown?: string;
      title: string;
    };
    expect(payload.title).toContain('经营分析');
    expect(payload.format).toBe('docx');
    expect(payload.markdown).toContain('收入');
  });

  it('点赞调用反馈接口并乐观回显；失败回滚并提示', async () => {
    mocks.config.mockResolvedValue(config(true));
    const assistant = { content: '回答', id: 'm-2', role: 'assistant', seq: 7 };
    (chat.current as ChatStub).messages.value = [assistant];
    (chat.current as ChatStub).sessionId.value = 's-1';
    mocks.setTurnFeedback.mockResolvedValue({
      comment: null,
      rating: 'good',
      reasonTags: [],
    });
    const root = mountView();
    await vi.waitFor(() =>
      expect(root.querySelector('[aria-label="点赞"]')).not.toBeNull(),
    );
    root.querySelector<HTMLButtonElement>('[aria-label="点赞"]')?.click();

    await vi.waitFor(() =>
      expect(mocks.setTurnFeedback).toHaveBeenCalledWith('s-1', 7, {
        comment: null,
        rating: 'good',
        reasonTags: [],
      }),
    );
    // 乐观更新 + 成功 toast
    expect((chat.current as ChatStub).messages.value[0]?.feedback?.rating).toBe(
      'good',
    );
    await vi.waitFor(() =>
      expect(root.querySelector('[aria-label="取消点赞"]')).not.toBeNull(),
    );
    await vi.waitFor(() =>
      expect(mocks.toast).toHaveBeenCalledWith('反馈已提交'),
    );
  });

  it('反馈提交失败时回滚选中态并 toast 提示', async () => {
    mocks.config.mockResolvedValue(config(true));
    const assistant = { content: '回答', id: 'm-2', role: 'assistant', seq: 7 };
    (chat.current as ChatStub).messages.value = [assistant];
    (chat.current as ChatStub).sessionId.value = 's-1';
    mocks.setTurnFeedback.mockRejectedValue(new Error('服务开小差'));
    const root = mountView();
    await vi.waitFor(() =>
      expect(root.querySelector('[aria-label="点赞"]')).not.toBeNull(),
    );
    root.querySelector<HTMLButtonElement>('[aria-label="点赞"]')?.click();

    await vi.waitFor(() =>
      expect(
        (chat.current as ChatStub).messages.value[0]?.feedback ?? null,
      ).toBeNull(),
    );
    expect(root.querySelector('[aria-label="点赞"]')).not.toBeNull();
    await vi.waitFor(() =>
      expect(mocks.toast).toHaveBeenCalledWith('服务开小差'),
    );
  });

  it('思考过程默认收起，展开后可读', async () => {
    mocks.config.mockResolvedValue(config(true));
    (chat.current as ChatStub).messages.value = [
      {
        content: '最终回答',
        id: 'm-3',
        reasoning: '先分析再作答',
        role: 'assistant',
      },
    ];
    const root = mountView();
    await vi.waitFor(() =>
      expect(root.querySelector('.ai-reasoning__toggle')).not.toBeNull(),
    );
    expect(root.querySelector('.ai-reasoning__text')).toBeNull();

    root.querySelector<HTMLButtonElement>('.ai-reasoning__toggle')?.click();
    await vi.waitFor(() =>
      expect(root.querySelector('.ai-reasoning__text')?.textContent).toContain(
        '先分析再作答',
      ),
    );
  });

  it('多模型时可切换模型并二次确认', async () => {
    mocks.config.mockResolvedValue(
      config(true, [], {
        models: [
          { displayName: '标准模型', isDefault: true, modelKey: 'm1' },
          { displayName: '深度模型', isDefault: false, modelKey: 'm2' },
        ],
      }),
    );
    mocks.confirm.mockResolvedValue(true);
    const root = mountView();
    await vi.waitFor(() =>
      expect(root.querySelector('[aria-label="切换模型"]')).not.toBeNull(),
    );

    root.querySelector<HTMLButtonElement>('[aria-label="切换模型"]')?.click();
    await vi.waitFor(() =>
      expect(root.querySelectorAll('.ai-option')).toHaveLength(2),
    );
    root.querySelectorAll<HTMLButtonElement>('.ai-option')[1]?.click();

    await vi.waitFor(() =>
      expect(mocks.switchModel).toHaveBeenCalledWith('m2'),
    );
    expect(mocks.refresh).toHaveBeenCalled();
  });

  it('展示上下文用量并可查看明细', async () => {
    mocks.config.mockResolvedValue(config(true));
    (chat.current as ChatStub).contextUsage.value = {
      budgetTokens: 1000,
      compacted: false,
      percent: 0.82,
      retainedMessages: 4,
      retainedTurns: 2,
      summaryTokens: 0,
      usedTokens: 820,
    };
    const root = mountView();
    await vi.waitFor(() =>
      expect(root.querySelector('.ai-usage-bar')?.textContent).toContain('82%'),
    );

    root.querySelector<HTMLButtonElement>('.ai-usage-bar')?.click();
    await vi.waitFor(() =>
      expect(root.querySelector('.ai-usage-detail')).not.toBeNull(),
    );
    expect(root.textContent).toContain('已使用 820 / 1K');
    // 预算口径是字符、已用是 token 估算，剩余只能按百分比展示
    expect(root.textContent).toContain('剩余 18%');
    expect(root.textContent).not.toContain('剩余 180 tokens');
  });

  it('降级提示可关闭且不重复出现', async () => {
    mocks.config.mockResolvedValue(config(true));
    (chat.current as ChatStub).degradedFrom.value = 'm1';
    const root = mountView();
    await vi.waitFor(() =>
      expect(root.querySelector('.ai-status__degraded')).not.toBeNull(),
    );

    root.querySelector<HTMLButtonElement>('.ai-status__close')?.click();
    await nextTick();
    expect(root.querySelector('.ai-status__degraded')).toBeNull();
  });

  it('历史会话展示作用域标签', async () => {
    mocks.config.mockResolvedValue(config(true));
    (sessionStore.current as SessionsStub).sessions.value = [
      {
        agentId: '5',
        modelKey: 'm1',
        sessionId: 's3',
        title: '智能体对话',
        turnCount: 1,
      },
    ];
    const root = mountView();
    await vi.waitFor(() =>
      expect(root.querySelector('.ai-toolbar')).not.toBeNull(),
    );
    root.querySelectorAll<HTMLButtonElement>('.ai-toolbar__btn')[0]?.click();
    await vi.waitFor(() =>
      expect(root.querySelector('.ai-history__scope')?.textContent).toContain(
        '智能体',
      ),
    );
  });

  it('流式中展示最近阶段提示', async () => {
    mocks.config.mockResolvedValue(config(true));
    const chatState = chat.current as ChatStub;
    chatState.streaming.value = true;
    chatState.phases.value = ['正在检索知识库', '正在浏览文档目录'];
    const root = mountView();

    await vi.waitFor(() =>
      expect(root.querySelector('.ai-notice--phase')?.textContent).toContain(
        '正在浏览文档目录',
      ),
    );
  });

  it('存在 notice 时优先展示 notice，不再重复阶段提示', async () => {
    mocks.config.mockResolvedValue(config(true));
    const chatState = chat.current as ChatStub;
    chatState.streaming.value = true;
    chatState.notice.value = '会话已降级';
    chatState.phases.value = ['正在浏览文档目录'];
    const root = mountView();

    await vi.waitFor(() => expect(root.textContent).toContain('会话已降级'));
    expect(root.querySelector('.ai-notice--phase')).toBeNull();
  });
});
