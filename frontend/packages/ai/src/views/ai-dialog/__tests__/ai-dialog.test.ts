import type { AiRuntimeInfo, AiToolActionResult } from '@mud/contracts/ai';

import type { AiDialogProps } from '../dialog-props';

import {
  flushPromises,
  shallowMount,
  config as testUtilsConfig,
} from '@vue/test-utils';
import { defineComponent, ref } from 'vue';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import AiDialog from '../../ai-dialog.vue';
import ChatComposer from '../../components/chat-composer.vue';
import ChatHeader from '../../components/chat-header.vue';
import ConsentDialog from '../../components/consent-dialog.vue';
import DocumentSaveDialog from '../../components/document-save-dialog.vue';
import PendingActionCard from '../../components/pending-action-card.vue';
import { AI_VIEW_CONTEXT } from '../../provider';

/** 测试断言用：取值失败立即抛错，替代非空断言的静默放行 */
function must<T>(value: null | T | undefined): T {
  if (value === null || value === undefined) {
    throw new Error('缺少期望的 DOM/对象');
  }
  return value;
}

// Spin 等容器被浅化后仍需渲染默认插槽，否则内部输入区/卡片找不到
testUtilsConfig.global.renderStubDefaultSlot = true;

const coreMock = vi.hoisted(() => ({
  attachments: null as null | Record<string, any>,
  chat: null as null | Record<string, any>,
  sessions: null as null | Record<string, any>,
}));

vi.mock('@mud/core/ai', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@mud/core/ai')>();
  return {
    ...actual,
    useAiAttachments: () => coreMock.attachments,
    useAiChat: () => coreMock.chat,
    useAiSessions: () => coreMock.sessions,
  };
});

const messageMock = vi.hoisted(() => ({
  error: vi.fn(),
  success: vi.fn(),
  warning: vi.fn(),
}));

vi.mock('antdv-next', async (importOriginal) => {
  const actual = await importOriginal<typeof import('antdv-next')>();
  return { ...actual, message: messageMock };
});

function createChat() {
  return {
    activeModelKey: ref(''),
    agentId: ref(null),
    cancelPendingAction: vi.fn(async () => {}),
    clear: vi.fn(async () => {}),
    clearError: vi.fn(),
    clearNotice: vi.fn(),
    confirmPendingAction: vi.fn(
      async () => ({ billCode: 'doc-1', success: true }) as AiToolActionResult,
    ),
    submitWaitingAction: vi.fn(
      async () => ({ success: true }) as AiToolActionResult,
    ),
    contextUsage: ref(null),
    degradedFrom: ref(''),
    editResend: vi.fn(async () => {}),
    effectiveParameters: ref(null),
    error: ref(''),
    knowledgeBaseId: ref(null),
    loadContextUsage: vi.fn(async () => {}),
    messages: ref([]),
    modelKey: ref(''),
    newSession: vi.fn(),
    notice: ref(''),
    openSession: vi.fn(),
    pendingAction: ref(null),
    pendingActionBusy: ref(false),
    phases: ref([]),
    pushActive: ref(false),
    recommendedQuestions: ref([]),
    regenerate: vi.fn(async () => {}),
    send: vi.fn(async () => true),
    sessionId: ref(''),
    setAgent: vi.fn(),
    setModel: vi.fn(),
    setQuestionRecommend: vi.fn(),
    setSamplingOverride: vi.fn(),
    abort: vi.fn(),
    preempt: vi.fn(async () => true),
    stop: vi.fn(),
    streaming: ref(false),
    switchAgent: vi.fn(async () => {}),
    switchModel: vi.fn(async () => {}),
    switchScope: vi.fn(),
  };
}

function createSessions() {
  return {
    clearCompactions: vi.fn(),
    compactions: ref([]),
    error: ref(''),
    hasMore: ref(false),
    loadCompactions: vi.fn(async () => {}),
    loadMore: vi.fn(async () => {}),
    loadTurns: vi.fn(async () => []),
    loading: ref(false),
    refresh: vi.fn(async () => {}),
    remove: vi.fn(async () => true),
    sessions: ref([]),
  };
}

function createAttachments() {
  return {
    add: vi.fn(async () => {}),
    clear: vi.fn(),
    items: ref([]),
    remove: vi.fn(),
    retry: vi.fn(async () => true),
    toRequestAttachments: vi.fn(() => []),
    uploading: ref(false),
  };
}

function createConfig(): AiRuntimeInfo {
  return {
    agents: [
      {
        agentId: 'a1',
        agentKey: 'agent-a',
        allowModelOverride: true,
        basic: {},
        modelKey: 'm1',
        name: '智能体一',
        versionNo: 1,
      },
    ],
    attachmentConsented: false,
    attachmentEnabled: false,
    attachmentMaxFiles: 5,
    attachmentRequireConsent: false,
    defaultAgentId: 'a1',
    defaultModelKey: 'm1',
    enabled: true,
    maxMessages: 20,
    models: [
      {
        displayName: '模型一',
        isDefault: true,
        modelKey: 'm1',
        supportsTools: false,
        supportsVision: false,
      },
      {
        displayName: '模型二',
        isDefault: false,
        modelKey: 'm2',
        supportsTools: false,
        supportsVision: false,
      },
    ],
    sessionTtlMinutes: 30,
    tools: [],
    userDefaultModelKey: null,
  };
}

function createPlatform(config: AiRuntimeInfo) {
  return {
    api: {
      config: vi.fn(async () => config),
      generateDocument: vi.fn(async () => 'doc-1'),
      grantConsent: vi.fn(async () => {}),
      revokeConsent: vi.fn(async () => {}),
      upload: vi.fn(),
    },
    confirm: vi.fn(async () => true),
    downloadCitation: vi.fn(async () => {}),
    getAccessToken: () => null,
    getClientId: () => null,
    hasPermission: vi.fn(() => true),
    openCitationSource: vi.fn(),
    openDocumentCenter: vi.fn(),
    streamUrl: '',
  };
}

function bindCoreMocks() {
  coreMock.chat = createChat();
  coreMock.sessions = createSessions();
  coreMock.attachments = createAttachments();
}

/** 消息列表被浅化后仍需暴露 scrollToBottom，否则发送流程会因缺少方法而中断 */
const ChatMessageListStub = defineComponent({
  emits: [
    'configure',
    'edit-resend',
    'open-citation',
    'regenerate',
    'save-as-document',
    'send-text',
  ],
  methods: {
    scrollToBottom: vi.fn(async () => {}),
  },
  name: 'ChatMessageList',
  template: '<div class="chat-message-list-stub" />',
});

async function mountShell(
  platformOverrides: Record<string, unknown> = {},
  propOverrides: Partial<AiDialogProps> = {},
  configOverrides: Partial<AiRuntimeInfo> = {},
) {
  const config = { ...createConfig(), ...configOverrides };
  const platform = {
    ...createPlatform(config),
    ...platformOverrides,
  };
  const props = {
    platform,
    ...propOverrides,
  } as AiDialogProps;
  const wrapper = shallowMount(AiDialog, {
    global: { stubs: { ChatMessageList: ChatMessageListStub } },
    props,
  });
  await flushPromises();
  return { config, platform, props, wrapper };
}

describe('ai-dialog.vue 壳', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    localStorage.clear();
    bindCoreMocks();
  });

  it('未传 props 时使用既定默认值', async () => {
    const config = createConfig();
    const wrapper = shallowMount(AiDialog, {
      global: { stubs: { ChatMessageList: ChatMessageListStub } },
      props: { platform: createPlatform(config) } as unknown as AiDialogProps,
    });
    await flushPromises();
    const props = wrapper.props();
    expect(props.embedded).toBe(false);
    expect(props.enableAgentPicker).toBe(true);
    expect(props.initialAgentId).toBeNull();
    expect(props.knowledgeBaseId).toBeNull();
    expect(props.lockAgent).toBe(false);
    expect(props.scopeName).toBe('');
    expect(props.showSessionSidebar).toBe(true);
    expect(props.previewAgentVersionId).toBeNull();
  });

  it('挂载即加载配置，并把平台上下文注入视图', async () => {
    const { platform, wrapper } = await mountShell();

    expect(platform.api.config).toHaveBeenCalledTimes(1);

    const provides = (
      wrapper.vm.$ as unknown as { provides: Record<symbol, unknown> }
    ).provides;
    const context = provides[AI_VIEW_CONTEXT] as {
      canDownloadCitation: () => boolean;
      confirm: (options: {
        content: string;
        title: string;
      }) => Promise<boolean>;
      downloadCitation: (citation: unknown) => Promise<void>;
      openCitationSource: (citation: unknown) => void;
    };
    expect(context.canDownloadCitation()).toBe(true);
    expect(typeof context.downloadCitation).toBe('function');
    await expect(
      context.confirm({ content: '内容', title: '标题' }),
    ).resolves.toBe(true);
    expect(platform.confirm).toHaveBeenCalledWith({
      content: '内容',
      title: '标题',
    });
  });

  it('输入区发送 / 停止与清空按钮接线到状态机', async () => {
    const { wrapper } = await mountShell();
    const chat = must(coreMock.chat);
    const composer = wrapper.findComponent(ChatComposer);

    await composer.vm.$emit('update:modelValue', '你好');
    await composer.vm.$emit('send');
    expect(chat.send).toHaveBeenCalledWith('你好', []);

    await composer.vm.$emit('stop');
    expect(chat.stop).toHaveBeenCalledTimes(1);

    await wrapper.findComponent(ChatHeader).vm.$emit('clear');
    expect(chat.clear).toHaveBeenCalledTimes(1);
  });

  it('模型切换经覆盖确认后落到状态机', async () => {
    const { wrapper } = await mountShell();
    const chat = must(coreMock.chat);

    await wrapper.findComponent(ChatHeader).vm.$emit('switch-model', 'm2');

    expect(chat.switchModel).toHaveBeenCalledWith('m2');
  });

  it('同意弹窗与保存文档弹窗提交接线到平台接口', async () => {
    const { platform, wrapper } = await mountShell();
    platform.api.upload = vi.fn();

    // 浮层直接挂在壳内：这里从子组件触发确认事件，验证到平台接口的链路
    const consent = wrapper.findComponent(ConsentDialog);
    expect(consent.props('open')).toBe(false);
    await consent.vm.$emit('confirm');
    expect(platform.api.grantConsent).toHaveBeenCalledTimes(1);

    const save = wrapper.findComponent(DocumentSaveDialog);
    await save.vm.$emit('confirm', {
      format: 'docx',
      tables: [],
      title: '标题',
    });
    expect(platform.api.generateDocument).toHaveBeenCalledTimes(1);
  });

  it('config 链路待办卡片确认接线到提案执行', async () => {
    must(coreMock.chat).pendingAction.value = { actionKind: 'document' };
    const { wrapper } = await mountShell();

    const card = wrapper.findComponent(PendingActionCard);
    expect(card.exists()).toBe(true);
    await card.vm.$emit('confirm');

    expect(must(coreMock.chat).confirmPendingAction).toHaveBeenCalledTimes(1);
    expect(messageMock.success).toHaveBeenCalledWith('已生成文档（ID：doc-1）');
  });

  it('编排挂起确认应走恢复端点并透传卡片载荷', async () => {
    must(coreMock.chat).pendingAction.value = {
      actionKind: 'user_fillup',
      runId: 7,
    };
    const { wrapper } = await mountShell();

    const card = wrapper.findComponent(PendingActionCard);
    expect(card.exists()).toBe(true);
    await card.vm.$emit('confirm', { email: 'a@b.c' });

    expect(must(coreMock.chat).submitWaitingAction).toHaveBeenCalledWith({
      email: 'a@b.c',
    });
    expect(must(coreMock.chat).confirmPendingAction).not.toHaveBeenCalled();
  });

  it('编排挂起驳回应按动作类型分流', async () => {
    const chat = must(coreMock.chat);
    chat.pendingAction.value = { actionKind: 'approval', runId: 7 };
    const approval = await mountShell();
    await approval.wrapper.findComponent(PendingActionCard).vm.$emit('cancel');
    expect(chat.submitWaitingAction).toHaveBeenCalledWith({ approved: false });

    chat.submitWaitingAction.mockClear();
    chat.pendingAction.value = { actionKind: 'user_fillup', runId: 7 };
    const fillUp = await mountShell();
    await fillUp.wrapper.findComponent(PendingActionCard).vm.$emit('cancel');
    expect(chat.cancelPendingAction).toHaveBeenCalledTimes(1);
    expect(chat.submitWaitingAction).not.toHaveBeenCalled();
  });

  it('卸载时中止在途流', async () => {
    const { wrapper } = await mountShell();
    const abort = must(coreMock.chat).abort as ReturnType<typeof vi.fn>;
    wrapper.unmount();
    expect(abort).toHaveBeenCalledTimes(1);
  });

  it('embedded 形态只改根节点间距类名', async () => {
    const plain = await mountShell();
    expect(plain.wrapper.classes()).toContain('gap-3');

    const embedded = await mountShell({}, { embedded: true });
    expect(embedded.wrapper.classes()).toContain('gap-2');
    expect(embedded.wrapper.classes()).not.toContain('gap-3');
  });
});
