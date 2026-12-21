import { createApp, ref } from 'vue';

import { afterEach, describe, expect, it, vi } from 'vitest';

import { useAiRuntime } from '../use-ai-runtime';

const mocks = vi.hoisted(() => ({
  confirm: vi.fn(),
  myQuota: vi.fn(),
  switchAgent: vi.fn(),
  switchModel: vi.fn(),
  toast: vi.fn(),
}));

vi.mock('@/adapters/mobile-ui', () => ({
  Dialog: { confirm: mocks.confirm },
  showToast: mocks.toast,
}));

type Runtime = ReturnType<typeof useAiRuntime>;

function makeChat() {
  return {
    activeModelKey: ref('m1'),
    agentId: ref<null | string>(null),
    contextUsage: ref<null | { percent: number }>(null),
    degradedFrom: ref(''),
    knowledgeBaseId: ref<null | string>(null),
    messages: ref<unknown[]>([]),
    modelKey: ref('m1'),
    streaming: ref(false),
    setAgent: vi.fn(),
    setModel: vi.fn(),
    switchAgent: mocks.switchAgent,
    switchModel: mocks.switchModel,
  };
}

function configWith(overrides: Record<string, unknown> = {}) {
  return {
    agents: [],
    enabled: true,
    models: [
      {
        displayName: '一',
        isDefault: false,
        modelKey: 'm1',
        supportsTools: true,
      },
      {
        displayName: '二',
        isDefault: false,
        modelKey: 'm2',
        supportsTools: true,
      },
    ],
    ...overrides,
  };
}

const defaultApi = () => ({ config: vi.fn(), myQuota: mocks.myQuota }) as never;

let app: ReturnType<typeof createApp> | undefined;

function mount(
  run: (rt: Runtime) => void,
  chat = makeChat(),
  apiImpl: never = defaultApi(),
) {
  let rt!: Runtime;
  const root = document.createElement('div');
  document.body.append(root);
  app = createApp({
    setup() {
      rt = useAiRuntime(chat as never, apiImpl, { network: { online: true } });
      run(rt);
    },
    render: () => null,
  });
  app.mount(root);
  return () => rt;
}

afterEach(() => {
  app?.unmount();
  app = undefined;
  document.body.replaceChildren();
});

describe('useAiRuntime', () => {
  it('离线加载配置时给出断网文案且不请求接口', async () => {
    const config = vi.fn();
    const rt = useAiRuntime(
      makeChat() as never,
      { config, myQuota: mocks.myQuota } as never,
      { network: { online: false } },
    );
    void rt.loadConfig();
    await vi.waitFor(() => expect(rt.configLoading.value).toBe(false));
    expect(rt.configError.value).toBe('网络已断开，请恢复连接后重试。');
    expect(config).not.toHaveBeenCalled();
  });

  it('加载配置后写入默认模型与默认智能体', async () => {
    const chat = makeChat();
    chat.modelKey.value = '';
    const apiImpl = {
      config: vi.fn().mockResolvedValue({
        agents: [{ agentId: 'a9', name: '助手' }],
        defaultAgentId: 'a9',
        enabled: true,
        models: [{ modelKey: 'm2' }],
        userDefaultModelKey: 'm2',
      }),
      myQuota: mocks.myQuota,
    } as never;
    mount(
      (rt) => {
        void rt.loadConfig();
      },
      chat,
      apiImpl,
    );
    await vi.waitFor(() => expect(chat.setModel).toHaveBeenCalledWith('m2'));
    expect(chat.setAgent).toHaveBeenCalledWith('a9');
  });

  it('默认智能体绑定模型优先于用户偏好作为初始模型', async () => {
    const chat = makeChat();
    chat.modelKey.value = '';
    chat.setAgent.mockImplementation((value: null | string) => {
      chat.agentId.value = value;
    });
    chat.setModel.mockImplementation((key: string) => {
      chat.modelKey.value = key;
    });
    const apiImpl = {
      config: vi.fn().mockResolvedValue(
        configWith({
          agents: [
            {
              agentId: 'a1',
              allowModelOverride: true,
              modelKey: 'm1',
              name: '绑定智能体',
            },
          ],
          defaultAgentId: 'a1',
          defaultModelKey: 'm2',
          userDefaultModelKey: 'm2',
        }),
      ),
      myQuota: mocks.myQuota,
    } as never;
    const get = mount(
      (rt) => {
        void rt.loadConfig();
      },
      chat,
      apiImpl,
    );
    await vi.waitFor(() => expect(get().agentBoundModelKey.value).toBe('m1'));
    expect(chat.setModel).toHaveBeenCalledWith('m1');
    expect(get().effectiveModelKey.value).toBe('m1');
    expect(get().modelOverridden.value).toBe(false);
  });

  it('切换模型与恢复默认后同步「我的默认」标注', async () => {
    const chat = makeChat();
    chat.setModel.mockImplementation((key: string) => {
      chat.modelKey.value = key;
    });
    mocks.switchModel.mockImplementation(async (key: string) => {
      chat.modelKey.value = key;
    });
    const apiImpl = {
      config: vi.fn().mockResolvedValue(configWith()),
      myQuota: mocks.myQuota,
    } as never;
    const get = mount(
      (rt) => {
        void rt.loadConfig();
      },
      chat,
      apiImpl,
    );
    await vi.waitFor(() => expect(get().config.value?.enabled).toBe(true));
    await expect(get().selectModel('m2')).resolves.toBe(true);
    expect(get().config.value?.userDefaultModelKey).toBe('m2');
    expect(
      get().modelOptions.value.find((item) => item.modelKey === 'm2')?.source,
    ).toBe('user');

    chat.agentId.value = 'a1';
    chat.modelKey.value = 'm2';
    const loaded = get().config.value;
    if (!loaded) throw new Error('缺少已加载的配置');
    loaded.agents = [
      {
        agentId: 'a1',
        allowModelOverride: true,
        modelKey: 'm1',
        name: '绑定智能体',
      },
    ] as never;
    await expect(get().restoreModel()).resolves.toBe(true);
    expect(get().config.value?.userDefaultModelKey).toBe('m1');
  });

  it('切换智能体后模型回落新智能体绑定模型', async () => {
    const chat = makeChat();
    chat.agentId.value = 'a1';
    chat.modelKey.value = 'm1';
    chat.setModel.mockImplementation((key: string) => {
      chat.modelKey.value = key;
    });
    mocks.switchAgent.mockImplementation(async (agentId: string) => {
      chat.agentId.value = agentId;
    });
    const apiImpl = {
      config: vi.fn().mockResolvedValue(
        configWith({
          agents: [
            {
              agentId: 'a1',
              allowModelOverride: true,
              modelKey: 'm1',
              name: '一号',
            },
            {
              agentId: 'a2',
              allowModelOverride: true,
              modelKey: 'm2',
              name: '二号',
            },
          ],
        }),
      ),
      myQuota: mocks.myQuota,
    } as never;
    const get = mount(
      (rt) => {
        void rt.loadConfig();
      },
      chat,
      apiImpl,
    );
    await vi.waitFor(() => expect(get().agents.value).toHaveLength(2));
    mocks.confirm.mockResolvedValueOnce(undefined);
    await expect(get().selectAgent('a2')).resolves.toBe(true);
    expect(mocks.switchAgent).toHaveBeenCalledWith('a2');
    expect(chat.setModel).toHaveBeenCalledWith('m2');
  });

  it('工具护栏禁用的模型不可选', async () => {
    const chat = makeChat();
    const apiImpl = {
      config: vi.fn().mockResolvedValue(
        configWith({
          models: [
            {
              displayName: '一',
              isDefault: false,
              modelKey: 'm1',
              supportsTools: true,
            },
            {
              displayName: '纯文本',
              isDefault: false,
              modelKey: 'm3',
              supportsTools: false,
            },
          ],
          tools: ['search'],
        }),
      ),
      myQuota: mocks.myQuota,
    } as never;
    const get = mount(
      (rt) => {
        void rt.loadConfig();
      },
      chat,
      apiImpl,
    );
    await vi.waitFor(() => expect(get().config.value?.enabled).toBe(true));
    await expect(get().selectModel('m3')).resolves.toBe(false);
    expect(mocks.switchModel).not.toHaveBeenCalled();
  });

  it('额度刷新用请求序号丢弃过期响应', async () => {
    mocks.myQuota.mockResolvedValue(null);
    const chat = makeChat();
    chat.modelKey.value = '';
    chat.setModel.mockImplementation((key: string) => {
      chat.modelKey.value = key;
    });
    const apiImpl = {
      config: vi.fn().mockResolvedValue({
        agents: [],
        enabled: true,
        models: [{ modelKey: 'm1' }],
      }),
      myQuota: mocks.myQuota,
    } as never;
    const get = mount(
      (rt) => {
        void rt.loadConfig();
      },
      chat,
      apiImpl,
    );
    await vi.waitFor(() => expect(mocks.myQuota).toHaveBeenCalled());
    mocks.myQuota.mockClear();

    let resolveFirst: (v: unknown) => void = () => {};
    let resolveSecond: (v: unknown) => void = () => {};
    mocks.myQuota
      .mockReturnValueOnce(
        new Promise((resolve) => (resolveFirst = resolve)) as never,
      )
      .mockReturnValueOnce(
        new Promise((resolve) => (resolveSecond = resolve)) as never,
      );
    const first = get().refreshQuota();
    const second = get().refreshQuota();
    resolveSecond({ remainingCalls: 3 });
    await second;
    resolveFirst({ remainingCalls: 9 });
    await first;
    expect(get().quota.value).toEqual({ remainingCalls: 3 });
  });

  it('额度提示区分不限与剩余用量', async () => {
    const get = mount(() => undefined);
    expect(get().quotaHint.value).toBe('');
    get().quota.value = {
      callLimit: 0,
      remainingCalls: 0,
      remainingTokens: 0,
      tokenLimit: 0,
    } as never;
    expect(get().quotaHint.value).toBe('今日额度：不限');
    get().quota.value = {
      callLimit: 10,
      remainingCalls: 4,
      remainingTokens: 300,
      tokenLimit: 1000,
    } as never;
    expect(get().quotaHint.value).toBe('今日剩余 4 次 / 300 token');
  });

  it('同模型切换直接成功且不弹确认框', async () => {
    const get = mount(() => undefined);
    await expect(get().selectModel('m1')).resolves.toBe(true);
    expect(mocks.confirm).not.toHaveBeenCalled();
    expect(mocks.switchModel).not.toHaveBeenCalled();
  });

  it('未绑定智能体时切换模型无需确认直接切换', async () => {
    const get = mount(() => undefined);
    await expect(get().selectModel('m2')).resolves.toBe(true);
    expect(mocks.confirm).not.toHaveBeenCalled();
    expect(mocks.switchModel).toHaveBeenCalledWith('m2');
  });

  it('覆盖智能体默认模型需二次确认，取消不落地', async () => {
    const chat = makeChat();
    chat.agentId.value = 'a1';
    const apiImpl = {
      config: vi.fn().mockResolvedValue(
        configWith({
          agents: [
            {
              agentId: 'a1',
              allowModelOverride: true,
              modelKey: 'm1',
              name: '智能体',
            },
          ],
          defaultAgentId: 'a1',
        }),
      ),
      myQuota: mocks.myQuota,
    } as never;
    const get = mount(
      (rt) => {
        void rt.loadConfig();
      },
      chat,
      apiImpl,
    );
    await vi.waitFor(() => expect(get().agentBoundModelKey.value).toBe('m1'));

    mocks.confirm.mockRejectedValueOnce(new Error('取消'));
    await expect(get().selectModel('m2')).resolves.toBe(false);
    expect(mocks.switchModel).not.toHaveBeenCalled();

    mocks.confirm.mockResolvedValueOnce(undefined);
    await expect(get().selectModel('m2')).resolves.toBe(true);
    expect(mocks.switchModel).toHaveBeenCalledWith('m2');
  });

  it('恢复默认调用 switchModel(bound)，生成中不提供', async () => {
    const chat = makeChat();
    chat.agentId.value = 'a1';
    chat.modelKey.value = 'm2';
    const apiImpl = {
      config: vi.fn().mockResolvedValue(
        configWith({
          agents: [
            {
              agentId: 'a1',
              allowModelOverride: true,
              modelKey: 'm1',
              name: '智能体',
            },
          ],
          defaultAgentId: 'a1',
        }),
      ),
      myQuota: mocks.myQuota,
    } as never;
    const get = mount(
      (rt) => {
        void rt.loadConfig();
      },
      chat,
      apiImpl,
    );
    await vi.waitFor(() => expect(get().modelOverridden.value).toBe(true));

    await expect(get().restoreModel()).resolves.toBe(true);
    expect(mocks.switchModel).toHaveBeenCalledWith('m1');
    expect(get().config.value?.userDefaultModelKey).toBe('m1');

    chat.streaming.value = true;
    await expect(get().restoreModel()).resolves.toBe(false);
    expect(mocks.switchModel).toHaveBeenCalledTimes(1);
  });

  it('切换到相同智能体直接返回', async () => {
    const chat = makeChat();
    chat.agentId.value = 'a1';
    const get = mount(() => undefined, chat);
    await expect(get().selectAgent('a1')).resolves.toBe(false);
    expect(mocks.confirm).not.toHaveBeenCalled();
  });

  it('智能体禁止覆盖模型时锁定入口且 selectModel 被短路', async () => {
    const chat = makeChat();
    chat.agentId.value = 'a1';
    const apiImpl = {
      config: vi.fn().mockResolvedValue(
        configWith({
          agents: [
            {
              agentId: 'a1',
              allowModelOverride: false,
              modelKey: 'm1',
              name: '锁',
            },
          ],
          defaultAgentId: 'a1',
        }),
      ),
      myQuota: mocks.myQuota,
    } as never;
    const get = mount(
      (rt) => {
        void rt.loadConfig();
      },
      chat,
      apiImpl,
    );
    await vi.waitFor(() => expect(get().modelLocked.value).toBe(true));
    expect(get().canSwitchModel.value).toBe(false);
    await expect(get().selectModel('m2')).resolves.toBe(false);
    expect(mocks.confirm).not.toHaveBeenCalled();
    expect(mocks.switchModel).not.toHaveBeenCalled();
  });

  it('知识库作用域不做智能体模型锁定', async () => {
    const chat = makeChat();
    chat.agentId.value = 'a1';
    chat.knowledgeBaseId.value = 'k1';
    const apiImpl = {
      config: vi.fn().mockResolvedValue(
        configWith({
          agents: [
            {
              agentId: 'a1',
              allowModelOverride: false,
              modelKey: 'm1',
              name: '锁',
            },
          ],
          defaultAgentId: 'a1',
        }),
      ),
      myQuota: mocks.myQuota,
    } as never;
    const get = mount(
      (rt) => {
        void rt.loadConfig();
      },
      chat,
      apiImpl,
    );
    await vi.waitFor(() => expect(get().inKnowledgeScope.value).toBe(true));
    expect(get().modelLocked.value).toBe(false);
    expect(get().canSwitchModel.value).toBe(true);
  });

  it('部署需要工具时禁用不支持工具的模型候选', async () => {
    const chat = makeChat();
    const apiImpl = {
      config: vi.fn().mockResolvedValue(
        configWith({
          models: [
            {
              displayName: '一',
              isDefault: false,
              modelKey: 'm1',
              supportsTools: true,
            },
            {
              displayName: '纯文本',
              isDefault: false,
              modelKey: 'm3',
              supportsTools: false,
            },
          ],
          tools: ['search'],
        }),
      ),
      myQuota: mocks.myQuota,
    } as never;
    const get = mount(
      (rt) => {
        void rt.loadConfig();
      },
      chat,
      apiImpl,
    );
    await vi.waitFor(() => expect(get().config.value?.enabled).toBe(true));
    expect(
      get().modelOptions.value.find((item) => item.modelKey === 'm3')?.disabled,
    ).toBe(true);
  });

  it('生效模型为默认模型时选同模型不弹确认不重置', async () => {
    const chat = makeChat();
    chat.modelKey.value = '';
    const apiImpl = {
      config: vi.fn().mockResolvedValue(configWith({ defaultModelKey: 'm1' })),
      myQuota: mocks.myQuota,
    } as never;
    const get = mount(
      (rt) => {
        void rt.loadConfig();
      },
      chat,
      apiImpl,
    );
    await vi.waitFor(() => expect(get().effectiveModelKey.value).toBe('m1'));
    await expect(get().selectModel('m1')).resolves.toBe(true);
    expect(mocks.confirm).not.toHaveBeenCalled();
    expect(mocks.switchModel).not.toHaveBeenCalled();
  });

  it('上下文用量档位与降级可见性', async () => {
    const chat = makeChat();
    const get = mount(() => undefined, chat);
    expect(get().usageTone.value).toBe('');
    chat.contextUsage.value = { percent: 0.82 };
    expect(get().usageTone.value).toBe('is-warning');
    chat.contextUsage.value = { percent: 0.96 };
    expect(get().usageTone.value).toBe('is-danger');
    expect(get().usageRemainPercent.value).toBe(4);

    chat.degradedFrom.value = 'm1';
    expect(get().degradedVisible.value).toBe(true);
    get().dismissDegraded();
    expect(get().degradedVisible.value).toBe(false);
    await Promise.resolve();
  });
});
