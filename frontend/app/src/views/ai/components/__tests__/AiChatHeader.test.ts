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
  activeAgentId: null as ID | null,
  activeModelLabel: '备用模型',
  agentName: '默认智能体',
  agents: [] as { agentId: ID; name: string }[],
  canSwitchModel: false,
  currentModelName: '',
  degradedVisible: false,
  hasUsage: false,
  inKnowledgeScope: false,
  scopeTitle: '',
  usagePercent: 0,
  usageTone: '',
};

let app: ReturnType<typeof createApp> | undefined;

function mount(props: Partial<typeof baseProps> = {}) {
  const root = document.createElement('div');
  document.body.append(root);
  const events = {
    dismissDegraded: vi.fn(),
    history: vi.fn(),
    newSession: vi.fn(),
    openModels: vi.fn(),
    openUsage: vi.fn(),
    selectAgent: vi.fn(),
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

  it('多智能体且非知识库作用域时展示切换 chips', () => {
    const { events, root } = mount({
      activeAgentId: 'a1',
      agents: [
        { agentId: 'a1', name: '客服' },
        { agentId: 'a2', name: '分析' },
      ],
    });
    const chips = [...root.querySelectorAll('.ai-agent-chip')];
    expect(chips.length).toBe(2);
    expect(must(chips[0]).classList.contains('ai-agent-chip--active')).toBe(
      true,
    );
    must(chips[1]).dispatchEvent(new Event('click'));
    expect(events.selectAgent).toHaveBeenCalledWith('a2');
  });

  it('知识库作用域内不展示智能体 chips', () => {
    const { root } = mount({
      agents: [
        { agentId: 'a1', name: '客服' },
        { agentId: 'a2', name: '分析' },
      ],
      inKnowledgeScope: true,
      scopeTitle: '制度库',
    });
    expect(root.querySelector('.ai-agent-chip')).toBeNull();
  });

  it('用量与降级提示按状态展示并可关闭', () => {
    const { events, root } = mount({
      activeModelLabel: '旧模型',
      degradedVisible: true,
      hasUsage: true,
      usagePercent: 82,
      usageTone: 'is-warning',
    });
    const usage = root.querySelector('.ai-usage');
    expect(usage?.textContent?.trim()).toBe('上下文 82%');
    expect(usage?.classList.contains('is-warning')).toBe(true);
    usage?.dispatchEvent(new Event('click'));
    expect(events.openUsage).toHaveBeenCalled();

    const close = root.querySelector('.ai-status__close');
    expect(root.textContent).toContain('已降级到 旧模型');
    close?.dispatchEvent(new Event('click'));
    expect(events.dismissDegraded).toHaveBeenCalled();
  });
});
