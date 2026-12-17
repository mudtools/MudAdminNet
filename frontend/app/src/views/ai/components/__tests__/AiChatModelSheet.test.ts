import type { AiModelOption } from '@mud/contracts/ai';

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
  { displayName: '快速模型', modelKey: 'm1', supportsVision: false },
  { displayName: '视觉模型', modelKey: 'm2', supportsVision: true },
] as unknown as AiModelOption[];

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
  it('按模型渲染选项，当前模型高亮并展示视觉标签', () => {
    const { root } = mount('m2');
    const options = [...root.querySelectorAll('.ai-option')];
    expect(options.map((item) => item.textContent?.trim())).toEqual([
      '快速模型',
      '视觉模型视觉',
    ]);
    expect(must(options[1]).classList.contains('is-active')).toBe(true);
    expect(root.querySelector('.ai-option__tag')?.textContent).toBe('视觉');
  });

  it('点击选项抛出 modelKey', () => {
    const { root, select } = mount();
    must(root.querySelectorAll('.ai-option')[1]).dispatchEvent(
      new Event('click'),
    );
    expect(select).toHaveBeenCalledWith('m2');
  });
});
