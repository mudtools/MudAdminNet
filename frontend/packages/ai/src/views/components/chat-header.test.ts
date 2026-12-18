import { mount } from '@vue/test-utils';

import { describe, expect, it, vi } from 'vitest';

import ChatHeader from './chat-header.vue';

/**
 * antdv 的 Popover 默认懒渲染且走传送门，测试里替身化：
 * 触发区可点击、内容区点击后进入 DOM，从而覆盖「默认不可见 / 展开可见」两类断言。
 */
vi.mock('antdv-next', async (importOriginal) => {
  const actual = await importOriginal<typeof import('antdv-next')>();
  const { defineComponent, h, ref } = await import('vue');
  const PopoverStub = defineComponent({
    name: 'PopoverStub',
    setup(_props, { slots }) {
      const open = ref(false);
      return () =>
        h('div', { class: 'popover-stub' }, [
          h(
            'div',
            {
              class: 'popover-trigger',
              onClick: () => {
                open.value = !open.value;
              },
            },
            slots.default?.(),
          ),
          open.value
            ? h('div', { class: 'popover-content' }, slots.content?.())
            : null,
        ]);
    },
  });
  return { ...actual, Popover: PopoverStub };
});

const config = {
  enabled: true,
  maxMessages: 20,
  sessionTtlMinutes: 120,
  attachmentRequireConsent: true,
  attachmentConsented: true,
  tools: [{ description: '', name: 'search' }],
  models: [
    {
      displayName: '深度推理',
      modelKey: 'm1',
      supportsTools: true,
      supportsVision: true,
    },
    {
      displayName: '纯文本模型',
      modelKey: 'm2',
      supportsTools: false,
      supportsVision: false,
    },
  ],
} as never;

function mountHeader(props: Record<string, unknown> = {}) {
  return mount(ChatHeader, {
    props: {
      activeModelKey: 'm1',
      agentOptions: [],
      config,
      degradedFrom: '',
      historyEnabled: false,
      messageCount: 2,
      modelOptions: [
        { label: '深度推理', value: 'm1' },
        { label: '纯文本模型', value: 'm2' },
      ],
      selectedAgentId: null,
      selectedModelKey: 'm1',
      showAgentSelect: true,
      streaming: false,
      ...props,
    },
  });
}

function clickButton(
  wrapper: ReturnType<typeof mountHeader>,
  text: string,
): Promise<void> {
  const button = wrapper
    .findAll('button')
    .find((item) => item.text().includes(text));
  if (!button) {
    throw new Error(`未找到按钮：${text}`);
  }
  return button.trigger('click');
}

describe('ChatHeader 信息分层', () => {
  it('默认不展示上下文条数与工具数等技术参数', () => {
    const wrapper = mountHeader();
    expect(wrapper.text()).toContain('系统助手 · 默认编排');
    expect(wrapper.text()).not.toContain('上下文最多');
    expect(wrapper.text()).not.toContain('可用工具');
  });

  it('详情里工具数仅对模型治理权限可见', async () => {
    const admin = mountHeader({ canManageModels: true });
    await clickButton(admin, '详情');
    expect(admin.text()).toContain('上下文最多');
    expect(admin.text()).toContain('可用工具');
    expect(admin.text()).toContain('1 个');

    const biz = mountHeader({ canManageModels: false });
    await clickButton(biz, '详情');
    expect(biz.text()).toContain('上下文最多');
    expect(biz.text()).not.toContain('可用工具');
  });

  it('库内问答展示作用域标签并隐藏智能体下拉', () => {
    const wrapper = mountHeader({
      scopeName: '产品库',
      showAgentSelect: false,
    });
    expect(wrapper.text()).toContain('仅检索本库');
    expect(wrapper.find('.chat-header__agent').exists()).toBe(false);
    expect(wrapper.find('.chat-header__model').exists()).toBe(true);
  });

  it('降级后展示当前模型名并提示工具能力受限', () => {
    const wrapper = mountHeader({
      activeModelKey: 'm2',
      degradedFrom: 'm1',
      selectedModelKey: 'm2',
    });
    expect(wrapper.text()).toContain('已降级到 纯文本模型');
    expect(wrapper.text()).toContain('当前模型不调用工具');
  });

  it('历史入口只在窄屏提供且受开关控制', () => {
    expect(mountHeader().text()).not.toContain('历史');
    const narrow = mountHeader({ historyEnabled: true });
    const history = narrow
      .findAll('button')
      .find((item) => item.text().includes('历史'));
    expect(history).toBeTruthy();
    expect(history?.classes()).toContain('lg:hidden');
  });

  it('清空对话收在更多菜单，流式或空会话时禁用', async () => {
    const idle = mountHeader({ messageCount: 0 });
    expect(idle.text()).not.toContain('清空对话');
    await idle.find('button[aria-label="更多操作"]').trigger('click');
    const idleClear = idle
      .findAll('button')
      .find((item) => item.text().includes('清空对话'));
    expect(idleClear?.attributes('disabled')).toBeDefined();

    const busy = mountHeader({ streaming: true });
    await busy.find('button[aria-label="更多操作"]').trigger('click');
    const busyClear = busy
      .findAll('button')
      .find((item) => item.text().includes('清空对话'));
    expect(busyClear?.attributes('disabled')).toBeDefined();
  });

  it('点击更多菜单里的清空会抛出 clear 事件', async () => {
    const wrapper = mountHeader({ messageCount: 3 });
    await wrapper.find('button[aria-label="更多操作"]').trigger('click');
    await clickButton(wrapper, '清空对话');
    expect(wrapper.emitted('clear')).toHaveLength(1);
  });

  it('有智能体时操作行出现智能体下拉', () => {
    const wrapper = mountHeader({
      agentOptions: [{ agentId: 7, isBuiltIn: false, name: '流程助手' }],
      selectedAgentId: 7,
    });
    expect(wrapper.find('.chat-header__agent').exists()).toBe(true);
    expect(wrapper.find('.chat-header__model').exists()).toBe(true);
  });

  it('智能体下拉图标随选项渲染，不再叠加前缀图标；模型下拉保留前缀图标', () => {
    const wrapper = mountHeader({
      agentOptions: [{ agentId: 7, isBuiltIn: false, name: '流程助手' }],
      selectedAgentId: 7,
    });
    // 图标已由选项 label 提供，再加前缀会出现两个图标
    expect(
      wrapper.find('.chat-header__agent .ant-select-prefix').exists(),
    ).toBe(false);
    expect(wrapper.find('.chat-header__agent svg').exists()).toBe(true);
    const modelPrefix = wrapper.find('.chat-header__model .ant-select-prefix');
    expect(modelPrefix.exists()).toBe(true);
    expect(modelPrefix.find('svg').exists()).toBe(true);
  });

  it('标题以智能体为主，无智能体时展示默认编排兜底（PRD DES-02）', () => {
    const withAgent = mountHeader({
      agentOptions: [{ agentId: 7, isBuiltIn: false, name: '流程助手' }],
      selectedAgentId: 7,
    });
    expect(withAgent.text()).toContain('流程助手');
    expect(withAgent.text()).not.toContain('系统助手 · 默认编排');

    const fallback = mountHeader();
    expect(fallback.text()).toContain('系统助手 · 默认编排');
  });

  it('模型覆盖智能体绑定时展示标记与恢复入口，并抛出 restore 事件（PRD DES-01）', async () => {
    const wrapper = mountHeader({
      agentModelKey: 'm1',
      agentOptions: [{ agentId: 7, isBuiltIn: false, name: '流程助手' }],
      selectedAgentId: 7,
      selectedModelKey: 'm2',
    });
    expect(wrapper.text()).toContain('已切换模型');
    expect(
      wrapper.find('button[aria-label="恢复智能体默认模型"]').exists(),
    ).toBe(true);
    await wrapper
      .find('button[aria-label="恢复智能体默认模型"]')
      .trigger('click');
    expect(wrapper.emitted('restoreModel')).toHaveLength(1);

    const aligned = mountHeader({
      agentModelKey: 'm1',
      agentOptions: [{ agentId: 7, isBuiltIn: false, name: '流程助手' }],
      selectedAgentId: 7,
      selectedModelKey: 'm1',
    });
    expect(aligned.text()).not.toContain('已切换模型');
    expect(
      aligned.find('button[aria-label="恢复智能体默认模型"]').exists(),
    ).toBe(false);
  });

  it('锁定模型的智能体禁用模型下拉并展示锁定标记（PRD DES-04）', () => {
    const wrapper = mountHeader({
      agentModelKey: 'm1',
      agentOptions: [{ agentId: 7, isBuiltIn: false, name: '流程助手' }],
      modelLocked: true,
      selectedAgentId: 7,
      selectedModelKey: 'm1',
    });
    expect(wrapper.text()).toContain('智能体已锁定模型');
    expect(wrapper.find('.ant-select-disabled').exists()).toBe(true);
    expect(
      wrapper.find('button[aria-label="恢复智能体默认模型"]').exists(),
    ).toBe(false);
  });
});

describe('ChatHeader 额度与参数调试收纳', () => {
  it('额度信息常驻头部：受限橙色警示，不限中性展示，额度不可用不出现', () => {
    const unlimited = mountHeader({
      quotaHint: '今日额度：不限',
      quotaLimited: false,
    });
    expect(unlimited.text()).toContain('今日额度：不限');

    const limited = mountHeader({ quotaHint: '剩余 3 次', quotaLimited: true });
    expect(limited.text()).toContain('剩余 3 次');

    const missing = mountHeader({ quotaHint: '' });
    expect(missing.text()).not.toContain('今日额度');
  });

  it('今日额度收进详情弹层，额度不可用时不出现', async () => {
    const wrapper = mountHeader({ quotaHint: '剩余 3 次', quotaLimited: true });
    await clickButton(wrapper, '详情');
    expect(wrapper.text()).toContain('剩余 3 次');

    const missing = mountHeader({ quotaHint: '' });
    await clickButton(missing, '详情');
    expect(missing.text()).not.toContain('今日额度');
  });

  it('参数调试仅 debugSampling 注入时出现在头部，应用后透传 samplingApply', async () => {
    const absent = mountHeader();
    expect(absent.text()).not.toContain('参数调试');

    const wrapper = mountHeader({ debugSampling: true });
    await clickButton(wrapper, '参数调试');
    // antdv Button 会对两字文案插入空格（「应用」→「应 用」），去空白后再匹配
    const applyButton = wrapper
      .findAll('button')
      .find((item) => item.text().replace(/\s/g, '') === '应用');
    if (!applyButton) {
      throw new Error('未找到按钮：应用');
    }
    await applyButton.trigger('click');
    expect(wrapper.emitted('samplingApply')).toHaveLength(1);
    expect(wrapper.emitted('samplingApply')?.[0]).toStrictEqual([null]);
  });
});
