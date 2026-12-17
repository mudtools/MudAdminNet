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
    messages: ref<unknown[]>([]),
    modelKey: ref('m1'),
    setAgent: vi.fn(),
    setModel: vi.fn(),
    switchAgent: mocks.switchAgent,
    switchModel: mocks.switchModel,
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

  it('切换模型取消不落地，确认后才切换', async () => {
    mocks.confirm.mockRejectedValueOnce(new Error('取消'));
    const get = mount(() => undefined);
    await expect(get().selectModel('m2')).resolves.toBe(false);
    expect(mocks.switchModel).not.toHaveBeenCalled();

    mocks.confirm.mockResolvedValueOnce(undefined);
    await expect(get().selectModel('m2')).resolves.toBe(true);
    expect(mocks.switchModel).toHaveBeenCalledWith('m2');
  });

  it('切换到相同智能体直接返回', async () => {
    const chat = makeChat();
    chat.agentId.value = 'a1';
    const get = mount(() => undefined, chat);
    await expect(get().selectAgent('a1')).resolves.toBe(false);
    expect(mocks.confirm).not.toHaveBeenCalled();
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
