import { createApp, nextTick, ref } from 'vue';

import AiChatView from '@/views/ai/AiChatView.vue';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

const mocks = vi.hoisted(() => ({
  config: vi.fn(),
  confirm: vi.fn(),
  send: vi.fn(),
  stop: vi.fn(),
  switchAgent: vi.fn(),
  toast: vi.fn(),
}));

/** 状态机桩：只暴露视图用到的字段，便于断言视图契约而不触达 SSE。 */
const chat = {
  agentId: ref<null | number | string>(null),
  clear: vi.fn(),
  error: ref(''),
  messages: ref<{ content: string; id: string; role: 'assistant' | 'user' }[]>(
    [],
  ),
  modelKey: ref('m1'),
  notice: ref(''),
  recommendedQuestions: ref<string[]>([]),
  send: mocks.send,
  setAgent: vi.fn((value: null | number | string) => {
    chat.agentId.value = value;
  }),
  setModel: vi.fn(),
  stop: mocks.stop,
  streaming: ref(false),
  switchAgent: mocks.switchAgent,
};

vi.mock('@mud/core/ai', () => ({
  createAiApi: () => ({ config: mocks.config }),
  useAiChat: () => chat,
}));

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
            emit('update:modelValue', (event.target as HTMLTextAreaElement).value),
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
    showToast: mocks.toast,
  };
});

vi.mock('@/components/PageHeader.vue', async () => {
  const { defineComponent } = await import('vue');
  return { default: defineComponent({ render: () => null }) };
});

vi.mock('@/utils/inject', () => ({
  useRuntime: () => ({
    clientId: 'mud-app-2026',
    handleUnauthorized: () => undefined,
    http: {},
    session: { accessToken: 'token' },
  }),
}));

function config(enabled: boolean, agents: unknown[] = []) {
  return {
    agents,
    attachmentEnabled: false,
    defaultAgentId: null,
    defaultModelKey: 'm1',
    enabled,
    models: [{ displayName: '模型', isDefault: true, modelKey: 'm1' }],
    tools: [],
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

beforeEach(() => {
  vi.resetAllMocks();
  chat.messages.value = [];
  chat.streaming.value = false;
  chat.notice.value = '';
  chat.error.value = '';
  chat.recommendedQuestions.value = [];
  chat.agentId.value = null;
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
    await vi.waitFor(() => expect(mocks.send).toHaveBeenCalledWith('你好'));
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
    chat.streaming.value = true;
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
});
