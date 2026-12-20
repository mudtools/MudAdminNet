import type { ID } from '@mud/contracts';
import type { AiAgentOption } from '@mud/contracts/ai';

import { createApp, defineComponent, h } from 'vue';

import { afterEach, describe, expect, it, vi } from 'vitest';

import AiChatAgentSheet from '../AiChatAgentSheet.vue';

/** 测试断言用：取值失败立即抛错，替代非空断言的静默放行 */
function must<T>(value: null | T | undefined): T {
  if (value === null || value === undefined) {
    throw new Error('缺少期望的 DOM/对象');
  }
  return value;
}

vi.mock('@/adapters/mobile-ui', () => ({
  Icon: defineComponent({
    props: ['name'],
    setup(props: { name?: string }) {
      return () => h('span', { class: 'icon' }, props.name ?? '');
    },
  }),
  Popup: defineComponent({
    props: ['show'],
    setup(props: { show: boolean }, { slots }) {
      return () =>
        props.show ? h('div', { class: 'popup' }, slots.default?.()) : null;
    },
  }),
}));

const agents = [
  { agentId: 'a1', icon: 'lucide:brain', isBuiltIn: true, name: '客服' },
  { agentId: 'a2', icon: null, name: '分析' },
] as unknown as AiAgentOption[];

let app: ReturnType<typeof createApp> | undefined;

function mount(activeAgentId: ID | null = null) {
  const root = document.createElement('div');
  document.body.append(root);
  const select = vi.fn();
  const updateModelValue = vi.fn();
  app = createApp({
    render: () =>
      h(AiChatAgentSheet, {
        activeAgentId,
        agents,
        modelValue: true,
        onSelect: select,
        'onUpdate:modelValue': updateModelValue,
      }),
  });
  app.mount(root);
  return { root, select, updateModelValue };
}

afterEach(() => {
  app?.unmount();
  app = undefined;
  document.body.replaceChildren();
});

describe('AiChatAgentSheet', () => {
  it('列表渲染名称、内置标注与兜底图标，当前智能体高亮', () => {
    const { root } = mount('a1');
    const options = [...root.querySelectorAll('.ai-agent-option')];
    expect(options.length).toBe(2);
    expect(must(options[0]).classList.contains('is-active')).toBe(true);
    expect(must(options[0]).textContent).toContain('客服');
    expect(must(options[0]).textContent).toContain('内置');
    // Iconify 资产名映射到 Vant 图标；缺失时走统一兜底
    expect(must(must(options[0]).querySelector('.icon'))?.textContent).toBe(
      'bulb-o',
    );
    expect(must(must(options[1]).querySelector('.icon'))?.textContent).toBe(
      'service-o',
    );
  });

  it('点击选项抛出 agentId，关闭按钮回写 false', () => {
    const { root, select, updateModelValue } = mount();
    must(root.querySelectorAll('.ai-agent-option')[1]).dispatchEvent(
      new Event('click'),
    );
    expect(select).toHaveBeenCalledWith('a2');

    must(root.querySelector('.mud-sheet__close')).dispatchEvent(
      new Event('click'),
    );
    expect(updateModelValue).toHaveBeenCalledWith(false);
  });
});
