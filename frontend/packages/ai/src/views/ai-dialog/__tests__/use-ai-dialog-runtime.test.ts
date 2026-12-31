import type { AiRuntimeInfo } from '@mud/contracts/ai';

import type { AiDialogPlatform } from '../../types';
import type { AiDialogChat } from '../composable-types';
import type { AiDialogProps } from '../dialog-props';
import type { AiDialogSessionControls } from '../session-controls';

import { nextTick, reactive, ref } from 'vue';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import { useAiDialogRuntime } from '../composables/use-ai-dialog-runtime';
import { OVERRIDE_CONFIRM_KEY } from '../override-confirm';

function createSessionControls(): AiDialogSessionControls {
  return {
    invalidateSessionLoad: vi.fn(),
    refreshSessions: vi.fn(async () => {}),
    refreshSessionsIfVisible: vi.fn(),
  };
}

/** 测试断言用：取值失败立即抛错，替代非空断言的静默放行 */
function must<T>(value: null | T | undefined): T {
  if (value === null || value === undefined) {
    throw new Error('缺少期望的 DOM/对象');
  }
  return value;
}

function createChat() {
  const agentId = ref<null | string>(null);
  const modelKey = ref('');
  return {
    activeModelKey: ref(''),
    agentId,
    clear: vi.fn(async () => {}),
    clearError: vi.fn(),
    clearNotice: vi.fn(),
    contextUsage: ref(null),
    degradedFrom: ref(''),
    editResend: vi.fn(async () => true),
    effectiveParameters: ref(null),
    error: ref(''),
    knowledgeBaseId: ref(null),
    loadContextUsage: vi.fn(async () => {}),
    messages: ref([]),
    modelKey,
    newSession: vi.fn(),
    notice: ref(''),
    openSession: vi.fn(),
    pendingAction: ref(null),
    pendingActionBusy: ref(false),
    phases: ref([]),
    recommendedQuestions: ref([]),
    regenerate: vi.fn(async () => true),
    sessionId: ref(''),
    setAgent: vi.fn((value: null | string) => {
      agentId.value = value;
    }),
    setModel: vi.fn((value: string) => {
      modelKey.value = value;
    }),
    setQuestionRecommend: vi.fn(),
    setSamplingOverride: vi.fn(),
    stop: vi.fn(),
    streaming: ref(false),
    switchAgent: vi.fn(async (value: null | string) => {
      agentId.value = value;
    }),
    switchModel: vi.fn(async (value: string) => {
      modelKey.value = value;
    }),
    switchScope: vi.fn(),
    ...{},
  } as unknown as AiDialogChat;
}

function createConfig(overrides: Partial<AiRuntimeInfo> = {}): AiRuntimeInfo {
  return {
    enabled: true,
    agents: [],
    attachmentConsented: false,
    attachmentEnabled: true,
    attachmentMaxFiles: 5,
    attachmentRequireConsent: false,
    defaultModelKey: null,
    maxMessages: 20,
    models: [],
    sessionTtlMinutes: 30,
    tools: [],
    userDefaultModelKey: null,
    ...overrides,
  };
}

function createPlatform(overrides: Record<string, unknown> = {}) {
  return {
    api: {
      config: vi.fn(async () => createConfig()),
      generateDocument: vi.fn(),
      grantConsent: vi.fn(async () => {}),
      myQuota: vi.fn(async () => ({
        callLimit: 0,
        remainingCalls: 0,
        remainingTokens: 0,
        source: 'default',
        sourceName: '默认',
        tokenLimit: 0,
        usedCalls: 0,
        usedTokens: 0,
      })),
      revokeConsent: vi.fn(async () => {}),
    },
    confirm: vi.fn(async () => true),
    formatQuotaHint: undefined,
    getAccessToken: () => null,
    getClientId: () => null,
    hasPermission: vi.fn(() => false),
    streamUrl: '',
    ...overrides,
  } as unknown as AiDialogPlatform;
}

function createProps(
  platform: AiDialogPlatform,
  overrides: Partial<AiDialogProps> = {},
) {
  return reactive({
    embedded: false,
    enableAgentPicker: true,
    initialAgentId: null,
    initialPrompt: null,
    knowledgeBaseId: null,
    lockAgent: false,
    platform,
    previewAgentBasic: null,
    previewAgentVersionId: null,
    scopeName: '',
    showSessionSidebar: true,
    ...overrides,
  }) as AiDialogProps;
}

describe('use-ai-dialog-runtime', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    globalThis.localStorage.clear();
  });

  it('加载配置后按默认智能体与模型链完成首屏选中，并在多智能体时展示卡片墙', async () => {
    const chat = createChat();
    const platform = createPlatform({
      api: {
        config: vi.fn(async () =>
          createConfig({
            agents: [
              {
                agentId: 'a1',
                allowModelOverride: true,
                basic: {},
                modelKey: 'm-bound',
              },
              { agentId: 'a2', allowModelOverride: true, basic: {} },
            ] as never,
            defaultAgentId: 'a1',
            defaultModelKey: 'm-default',
            models: [
              { displayName: '绑定模型', modelKey: 'm-bound' },
              { displayName: '默认模型', modelKey: 'm-default' },
            ] as never,
          }),
        ),
      },
    });
    const props = createProps(platform);
    const sessionControls = createSessionControls();
    const refreshSessions = vi.fn(async () => {});
    sessionControls.refreshSessions = refreshSessions;
    const runtime = useAiDialogRuntime(chat, props, platform, {
      confirmPlatform: vi.fn(async () => true),
      sessionControls,
    });

    await runtime.loadConfig();

    expect(chat.setAgent).toHaveBeenCalledWith('a1');
    expect(chat.setModel).toHaveBeenCalledWith('m-bound');
    expect(runtime.picking.value).toBe(true);
    expect(runtime.configLoading.value).toBe(false);
    expect(refreshSessions).toHaveBeenCalled();
  });

  it('深链指定智能体时跳过卡片墙与本地会话恢复', async () => {
    const chat = createChat();
    const platform = createPlatform({
      api: {
        config: vi.fn(async () =>
          createConfig({
            agents: [
              { agentId: 'a1', allowModelOverride: true, basic: {} },
              { agentId: 'a2', allowModelOverride: true, basic: {} },
            ] as never,
            defaultAgentId: 'a1',
            defaultModelKey: 'm-default',
            models: [
              { displayName: '默认模型', modelKey: 'm-default' },
            ] as never,
          }),
        ),
      },
    });
    const props = createProps(platform, { initialAgentId: 'a2' });
    const sessionControls = createSessionControls();
    sessionControls.refreshSessions = vi.fn(async () => {});
    const restorer = vi.fn(async () => true);
    const runtime = useAiDialogRuntime(chat, props, platform, {
      confirmPlatform: vi.fn(async () => true),
      sessionControls,
    });

    await runtime.loadConfig(restorer);

    expect(chat.setAgent).toHaveBeenCalledWith('a2');
    expect(runtime.picking.value).toBe(false);
    expect(restorer).not.toHaveBeenCalled();
  });

  it('库内问答作用域下清空智能体并不进入卡片墙', async () => {
    const chat = createChat();
    const platform = createPlatform({
      api: {
        config: vi.fn(async () =>
          createConfig({
            agents: [
              { agentId: 'a1', allowModelOverride: true, basic: {} },
              { agentId: 'a2', allowModelOverride: true, basic: {} },
            ] as never,
            defaultAgentId: 'a1',
            defaultModelKey: 'm-default',
            models: [
              { displayName: '默认模型', modelKey: 'm-default' },
            ] as never,
          }),
        ),
      },
    });
    const props = createProps(platform, { knowledgeBaseId: 'kb-1' });
    const sessionControls = createSessionControls();
    const runtime = useAiDialogRuntime(chat, props, platform, {
      confirmPlatform: vi.fn(async () => true),
      sessionControls,
    });

    await runtime.loadConfig();

    expect(chat.setAgent).toHaveBeenLastCalledWith(null);
    expect(runtime.picking.value).toBe(false);
    expect(runtime.isScoped.value).toBe(true);
  });

  it('配置失败时写入错误文案并保持加载态收敛', async () => {
    const chat = createChat();
    const platform = createPlatform({
      api: { config: vi.fn(async () => Promise.reject(new Error('boom'))) },
    });
    const props = createProps(platform);
    const runtime = useAiDialogRuntime(chat, props, platform, {
      confirmPlatform: vi.fn(async () => true),
      sessionControls: createSessionControls(),
    });

    await runtime.loadConfig();

    expect(runtime.configError.value).toBe('boom');
    expect(runtime.configLoading.value).toBe(false);
  });

  it('初始提示词只应用一次，后续外部变更不覆盖用户输入', async () => {
    const chat = createChat();
    const platform = createPlatform();
    const props = createProps(platform, { initialPrompt: '你好' });
    const runtime = useAiDialogRuntime(chat, props, platform, {
      confirmPlatform: vi.fn(async () => true),
      sessionControls: createSessionControls(),
    });

    expect(runtime.draft.value).toBe('你好');
    props.initialPrompt = '改口';
    await Promise.resolve();
    expect(runtime.draft.value).toBe('你好');
  });

  it('权限派生：模型管理与智能体编辑分别跟随权限码', () => {
    const chat = createChat();
    const platform = createPlatform({
      hasPermission: vi.fn((code: string) => code === 'ai:model:list'),
    });
    const props = createProps(platform);
    const runtime = useAiDialogRuntime(chat, props, platform, {
      confirmPlatform: vi.fn(async () => true),
      sessionControls: createSessionControls(),
    });

    expect(runtime.canManageModels.value).toBe(true);
    expect(runtime.canManageAgents.value).toBe(false);
  });

  it('配额请求竞态：仅最后一次响应生效', async () => {
    const quota = {
      callLimit: 0,
      remainingCalls: 0,
      remainingTokens: 0,
      source: 'default',
      sourceName: '默认',
      tokenLimit: 0,
      usedCalls: 0,
      usedTokens: 0,
    };
    const resolvers: Array<(value: unknown) => void> = [];
    const chat = createChat();
    const platform = createPlatform({
      api: {
        config: vi.fn(async () => createConfig()),
        myQuota: vi.fn(
          () =>
            new Promise((resolve) => {
              resolvers.push(resolve);
            }),
        ),
      },
      formatQuotaHint: () => '今日额度：不限',
    });
    const props = createProps(platform);
    const runtime = useAiDialogRuntime(chat, props, platform, {
      confirmPlatform: vi.fn(async () => true),
      sessionControls: createSessionControls(),
    });
    runtime.config.value = createConfig({
      defaultModelKey: 'm1',
      enabled: true,
      models: [{ displayName: 'M1', modelKey: 'm1' }] as never,
    });
    await nextTick();
    vi.mocked(platform.api.myQuota).mockClear();
    resolvers.length = 0;

    runtime.refreshQuota();
    runtime.refreshQuota();
    expect(platform.api.myQuota).toHaveBeenCalledTimes(2);

    must(resolvers[1])(quota);
    await Promise.resolve();
    must(resolvers[0])({ ...quota, source: 'stale' });
    await Promise.resolve();
    await Promise.resolve();

    expect(runtime.quota.value?.source).toBe('default');
  });

  it('覆盖智能体默认模型的确认记忆键读写与重置', async () => {
    const chat = createChat();
    const confirmWithCheckbox = vi.fn(async () => ({
      checked: true,
      confirmed: true,
    }));
    const platform = createPlatform({ confirmWithCheckbox });
    const props = createProps(platform);
    const runtime = useAiDialogRuntime(chat, props, platform, {
      confirmPlatform: vi.fn(async () => true),
      sessionControls: createSessionControls(),
    });
    await runtime.loadConfig();
    // 选中绑定 m-bound 的智能体，并把会话模型置为该绑定值
    runtime.config.value = createConfig({
      agents: [
        {
          agentId: 'a1',
          allowModelOverride: true,
          basic: {},
          modelKey: 'm-bound',
        },
      ] as never,
      defaultModelKey: 'm-default',
      models: [
        { displayName: '绑定模型', modelKey: 'm-bound' },
        { displayName: '其他模型', modelKey: 'm-other' },
      ] as never,
    });
    chat.agentId.value = 'a1';
    chat.modelKey.value = 'm-bound';
    expect(runtime.selectedModelKey.value).toBe('m-bound');

    await runtime.handleModelChange('m-other');
    expect(confirmWithCheckbox).toHaveBeenCalledTimes(1);
    expect(globalThis.localStorage.getItem(OVERRIDE_CONFIRM_KEY)).toBe('1');
    expect(chat.switchModel).toHaveBeenCalledWith('m-other');

    // 记忆生效：再次覆盖不再弹确认
    chat.modelKey.value = 'm-bound';
    await runtime.handleModelChange('m-other');
    expect(confirmWithCheckbox).toHaveBeenCalledTimes(1);

    // 重置记忆后恢复确认（先把会话模型置回绑定值，否则会被视为未覆盖）
    chat.modelKey.value = 'm-bound';
    globalThis.localStorage.removeItem(OVERRIDE_CONFIRM_KEY);
    await runtime.handleModelChange('m-other');
    expect(confirmWithCheckbox).toHaveBeenCalledTimes(2);
  });

  it('未注入复选框能力时回落普通确认入口', async () => {
    const chat = createChat();
    const confirmPlatform = vi.fn(async () => true);
    const platform = createPlatform({ confirmWithCheckbox: undefined });
    const props = createProps(platform);
    const runtime = useAiDialogRuntime(chat, props, platform, {
      confirmPlatform,
      sessionControls: createSessionControls(),
    });
    runtime.config.value = createConfig({
      agents: [
        {
          agentId: 'a1',
          allowModelOverride: true,
          basic: {},
          modelKey: 'm-bound',
        },
      ] as never,
      models: [
        { displayName: '绑定模型', modelKey: 'm-bound' },
        { displayName: '其他模型', modelKey: 'm-other' },
      ] as never,
    });
    chat.agentId.value = 'a1';
    chat.modelKey.value = 'm-bound';

    await runtime.handleModelChange('m-other');

    expect(confirmPlatform).toHaveBeenCalledTimes(1);
    expect(globalThis.localStorage.getItem(OVERRIDE_CONFIRM_KEY)).toBeNull();
  });

  it('推荐问题开关优先跟随草稿预览配置', async () => {
    const chat = createChat();
    const platform = createPlatform();
    const props = createProps(platform, {
      previewAgentBasic: { questionRecommend: true } as never,
    });
    useAiDialogRuntime(chat, props, platform, {
      confirmPlatform: vi.fn(async () => true),
      sessionControls: createSessionControls(),
    });

    expect(chat.setQuestionRecommend).toHaveBeenCalledWith(true);
  });

  it('配置请求竞态：先发起的过期响应晚到被丢弃，仅最后一次生效', async () => {
    const resolvers: Array<(value: AiRuntimeInfo) => void> = [];
    const chat = createChat();
    const platform = createPlatform({
      api: {
        config: vi.fn(
          () =>
            new Promise<AiRuntimeInfo>((resolve) => {
              resolvers.push(resolve);
            }),
        ),
      },
    });
    const props = createProps(platform);
    const runtime = useAiDialogRuntime(chat, props, platform, {
      confirmPlatform: vi.fn(async () => true),
      sessionControls: createSessionControls(),
    });

    const first = runtime.loadConfig();
    const second = runtime.loadConfig();

    must(resolvers[1])(
      createConfig({
        agents: [
          { agentId: 'a2', allowModelOverride: true, basic: {} },
        ] as never,
        defaultAgentId: 'a2',
        defaultModelKey: 'm2',
        models: [{ displayName: 'M2', modelKey: 'm2' }] as never,
      }),
    );
    await second;
    expect(runtime.config.value?.defaultAgentId).toBe('a2');
    expect(runtime.configLoading.value).toBe(false);

    must(resolvers[0])(
      createConfig({
        agents: [
          { agentId: 'a1', allowModelOverride: true, basic: {} },
        ] as never,
        defaultAgentId: 'a1',
        defaultModelKey: 'm1',
        models: [{ displayName: 'M1', modelKey: 'm1' }] as never,
      }),
    );
    await first;

    expect(runtime.config.value?.defaultAgentId).toBe('a2');
    expect(runtime.configLoading.value).toBe(false);
    expect(chat.setAgent).toHaveBeenCalledWith('a2');
    expect(chat.setAgent).not.toHaveBeenCalledWith('a1');
    expect(chat.setModel).toHaveBeenCalledWith('m2');
  });

  it('模型选项带出来源标注且锁定态由智能体快照决定', async () => {
    const chat = createChat();
    const platform = createPlatform();
    const props = createProps(platform);
    const runtime = useAiDialogRuntime(chat, props, platform, {
      confirmPlatform: vi.fn(async () => true),
      sessionControls: createSessionControls(),
    });
    runtime.config.value = createConfig({
      agents: [
        {
          agentId: 'a1',
          allowModelOverride: false,
          basic: {},
          modelKey: 'm-bound',
        },
      ] as never,
      defaultModelKey: 'm-default',
      models: [
        { displayName: '绑定模型', modelKey: 'm-bound' },
        { displayName: '默认模型', modelKey: 'm-default' },
      ] as never,
      tools: ['search'],
    });
    chat.agentId.value = 'a1';

    expect(runtime.modelLocked.value).toBe(true);
    expect(
      runtime.modelOptions.value.some((item) => item.value === 'm-bound'),
    ).toBe(true);
    expect(runtime.enabled.value).toBe(true);
  });
});
