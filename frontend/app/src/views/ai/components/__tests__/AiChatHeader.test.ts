import type { ID } from '@mud/contracts';

import { createApp, defineComponent, h } from 'vue';

import { afterEach, describe, expect, it, vi } from 'vitest';

import AiChatHeader from '../AiChatHeader.vue';

/** 测试断言用：取值失败立即抛错，替代非空断言的静默放行 */
function must<T>(value: null | T | undefined): T {
  if (value === null || value === undefined) {
    throw new Error('缺少期望的 DOM/对象');
  }
  return value;
}

vi.mock('@/adapters/mobile-ui', () => ({
  Icon: defineComponent({ render: () => null }),
}));

const baseProps = {
  activeModelLabel: '备用模型',
  agentName: '默认智能体',
  agents: [] as {
    agentId: ID;
    icon?: null | string;
    isBuiltIn?: boolean;
    name: string;
  }[],
  canSwitchModel: false,
  canClear: false,
  currentModelName: '',
  degradedVisible: false,
  modelOverridden: false,
  modelLocked: false,
  inKnowledgeScope: false,
  scopeTitle: '',
};

let app: ReturnType<typeof createApp> | undefined;

function mount(props: Partial<typeof baseProps> = {}) {
  const root = document.createElement('div');
  document.body.append(root);
  const events = {
    clear: vi.fn(),
    dismissDegraded: vi.fn(),
    history: vi.fn(),
    newSession: vi.fn(),
    openAgents: vi.fn(),
    openModels: vi.fn(),
    restoreModel: vi.fn(),
  };
  const handlers = Object.fromEntries(
    Object.entries(events).map(([name, handler]) => [
      `on${must(name[0]).toUpperCase()}${name.slice(1)}`,
      handler,
    ]),
  );
  app = createApp({
    render: () => h(AiChatHeader, { ...baseProps, ...props, ...handlers }),
  });
  app.mount(root);
  return { events, root };
}

afterEach(() => {
  app?.unmount();
  app = undefined;
  document.body.replaceChildren();
});

describe('AiChatHeader', () => {
  it('历史与新会话按钮触发对应事件', () => {
    const { events, root } = mount();
    const buttons = [...root.querySelectorAll('.ai-toolbar__btn')];
    must(buttons[0]).dispatchEvent(new Event('click'));
    buttons
      .find((item) => item.textContent?.includes('新会话'))
      ?.dispatchEvent(new Event('click'));
    expect(events.history).toHaveBeenCalled();
    expect(events.newSession).toHaveBeenCalled();
  });

  it('知识库作用域内标题优先展示作用域名', () => {
    const { root } = mount({
      inKnowledgeScope: true,
      scopeTitle: '制度库',
      agentName: '默认',
    });
    expect(root.querySelector('.ai-toolbar__title')?.textContent?.trim()).toBe(
      '制度库',
    );
  });

  it('可切换模型时展示模型按钮与文案', () => {
    const { events, root } = mount({
      canSwitchModel: true,
      currentModelName: 'GPT',
    });
    const modelBtn = root.querySelector('[aria-label="切换模型"]');
    expect(modelBtn?.textContent).toContain('GPT');
    modelBtn?.dispatchEvent(new Event('click'));
    expect(events.openModels).toHaveBeenCalled();
  });

  it('智能体锁定模型时按钮仍展示、禁用并给出锁定文案', () => {
    const { root } = mount({
      canSwitchModel: false,
      currentModelName: 'GPT',
      modelLocked: true,
    });
    const modelBtn = root.querySelector(
      '[aria-label="智能体已锁定模型，不可切换"]',
    );
    expect(modelBtn?.textContent).toContain('已锁定模型');
    expect((modelBtn as HTMLButtonElement | null)?.disabled).toBe(true);
  });

  it('清空按钮按 canClear 展示并触发事件', () => {
    const { events, root } = mount({ canClear: true });
    const btn = root.querySelector('[aria-label="清空当前会话"]');
    expect(btn?.textContent).toContain('清空');
    btn?.dispatchEvent(new Event('click'));
    expect(events.clear).toHaveBeenCalled();
  });

  it('覆盖态展示「已切换模型 / 恢复默认」并触发恢复', () => {
    const { events, root } = mount({ modelOverridden: true });
    const btn = root.querySelector('.ai-status__restore');
    expect(btn?.textContent).toContain('已切换模型');
    expect(btn?.textContent).toContain('恢复默认');
    btn?.dispatchEvent(new Event('click'));
    expect(events.restoreModel).toHaveBeenCalled();
  });

  it('多智能体且非知识库作用域时改用选择器入口，点击打开弹层', () => {
    const { events, root } = mount({
      agentName: '客服',
      agents: [
        { agentId: 'a1', name: '客服' },
        { agentId: 'a2', name: '分析' },
      ],
    });
    const selector = root.querySelector('.ai-toolbar__agent');
    expect(selector?.getAttribute('aria-label')).toBe('切换智能体');
    expect(selector?.textContent).toContain('客服');
    selector?.dispatchEvent(new Event('click'));
    expect(events.openAgents).toHaveBeenCalled();
  });

  it('知识库作用域或单智能体时不展示选择器入口', () => {
    const scoped = mount({
      agents: [
        { agentId: 'a1', name: '客服' },
        { agentId: 'a2', name: '分析' },
      ],
      inKnowledgeScope: true,
      scopeTitle: '制度库',
    });
    expect(scoped.root.querySelector('.ai-toolbar__agent')).toBeNull();

    const single = mount({ agents: [{ agentId: 'a1', name: '客服' }] });
    expect(single.root.querySelector('.ai-toolbar__agent')).toBeNull();
  });

  it('降级提示展示并可关闭；用量不再占用 header', () => {
    const { events, root } = mount({
      activeModelLabel: '旧模型',
      degradedVisible: true,
    });
    const close = root.querySelector('.ai-status__close');
    expect(root.textContent).toContain('已降级到 旧模型');
    close?.dispatchEvent(new Event('click'));
    expect(events.dismissDegraded).toHaveBeenCalled();
    expect(root.querySelector('.ai-usage')).toBeNull();
    expect(root.querySelector('.ai-usage-bar')).toBeNull();
  });
});
