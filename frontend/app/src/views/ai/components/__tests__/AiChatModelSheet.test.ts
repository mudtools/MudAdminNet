import type { AiModelChoiceItem } from '@mud/core/ai';

import { createApp, defineComponent, h } from 'vue';

import { afterEach, describe, expect, it, vi } from 'vitest';

import AiChatModelSheet from '../AiChatModelSheet.vue';

/** 测试断言用：取值失败立即抛错，替代非空断言的静默放行 */
function must<T>(value: null | T | undefined): T {
  if (value === null || value === undefined) {
    throw new Error('缺少期望的 DOM/对象');
  }
  return value;
}

vi.mock('@/adapters/mobile-ui', () => ({
  Icon: defineComponent({ render: () => null }),
  Popup: defineComponent({
    props: ['show'],
    setup(props: { show: boolean }, { slots }) {
      return () =>
        props.show ? h('div', { class: 'popup' }, slots.default?.()) : null;
    },
  }),
}));

const models = [
  {
    blockedReason: null,
    disabled: false,
    displayName: '快速模型',
    modelKey: 'm1',
    source: 'agent',
    supportsTools: true,
    supportsVision: false,
  },
  {
    blockedReason: null,
    disabled: false,
    displayName: '视觉模型',
    modelKey: 'm2',
    source: null,
    supportsTools: true,
    supportsVision: true,
  },
  {
    blockedReason: 'no-tools',
    disabled: true,
    displayName: '纯文本模型',
    modelKey: 'm3',
    source: 'user',
    supportsTools: false,
    supportsVision: false,
  },
] as unknown as AiModelChoiceItem[];

let app: ReturnType<typeof createApp> | undefined;

function mount(activeModelKey: null | string = null) {
  const root = document.createElement('div');
  document.body.append(root);
  const select = vi.fn();
  app = createApp({
    render: () =>
      h(AiChatModelSheet, {
        activeModelKey,
        modelValue: true,
        models,
        onSelect: select,
      }),
  });
  app.mount(root);
  return { root, select };
}

afterEach(() => {
  app?.unmount();
  app = undefined;
  document.body.replaceChildren();
});

describe('AiChatModelSheet', () => {
  it('渲染来源与视觉标签，当前模型高亮', () => {
    const { root } = mount('m2');
    const options = [...root.querySelectorAll('.ai-option')];
    expect(options.map((item) => item.textContent?.trim())).toEqual([
      '快速模型智能体默认',
      '视觉模型视觉',
      '纯文本模型我的默认不支持工具',
    ]);
    expect(must(options[1]).classList.contains('is-active')).toBe(true);
  });

  it('点击可用选项抛出 modelKey', () => {
    const { root, select } = mount();
    must(root.querySelectorAll('.ai-option')[1]).dispatchEvent(
      new Event('click'),
    );
    expect(select).toHaveBeenCalledWith('m2');
  });

  it('工具护栏禁用的模型展示原因且不可选择', () => {
    const { root, select } = mount();
    const blocked = must(root.querySelectorAll('.ai-option')[2]);
    expect(blocked.classList.contains('is-disabled')).toBe(true);
    expect((blocked as HTMLButtonElement).disabled).toBe(true);
    expect(blocked.textContent).toContain('不支持工具');
    blocked.dispatchEvent(new Event('click'));
    expect(select).not.toHaveBeenCalledWith('m3');
  });
});
