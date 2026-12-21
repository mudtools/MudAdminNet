import { createApp, defineComponent, h } from 'vue';

import { afterEach, describe, expect, it, vi } from 'vitest';

import AiChatUsageBar from '../AiChatUsageBar.vue';

vi.mock('@/adapters/mobile-ui', () => ({
  Icon: defineComponent({ render: () => null }),
}));

let app: ReturnType<typeof createApp> | undefined;

function mount(props: { percent?: number; tone?: string; visible?: boolean }) {
  const root = document.createElement('div');
  document.body.append(root);
  const open = vi.fn();
  app = createApp({
    render: () =>
      h(AiChatUsageBar, {
        percent: 0,
        tone: '',
        visible: false,
        ...props,
        onOpen: open,
      }),
  });
  app.mount(root);
  return { open, root };
}

afterEach(() => {
  app?.unmount();
  app = undefined;
  document.body.replaceChildren();
});

describe('AiChatUsageBar', () => {
  it('不可见时不渲染', () => {
    const { root } = mount({ visible: false });
    expect(root.querySelector('.ai-usage-bar')).toBeNull();
  });

  it('可见时展示用量百分比与警示色，点击打开用量详情', () => {
    const { open, root } = mount({
      percent: 82,
      tone: 'is-warning',
      visible: true,
    });
    const bar = root.querySelector('.ai-usage-bar');
    expect(bar?.textContent?.trim()).toBe('上下文 82%');
    expect(bar?.classList.contains('is-warning')).toBe(true);
    bar?.dispatchEvent(new Event('click'));
    expect(open).toHaveBeenCalled();
  });
});
