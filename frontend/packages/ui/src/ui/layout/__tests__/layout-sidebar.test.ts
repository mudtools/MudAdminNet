import type { Slots } from 'vue';

import { createApp, h, nextTick, ref } from 'vue';

import { describe, expect, it, vi } from 'vitest';

import LayoutSidebar from '../components/layout-sidebar.vue';

vi.mock('@mud/ui/adapter', async () => {
  const { h } = await import('vue');

  return {
    VbenScrollbar: {
      setup:
        (_: unknown, { slots }: { slots: Slots }) =>
        () =>
          h('div', slots.default?.()),
    },
  };
});

describe('LayoutSidebar', () => {
  it('keeps the hidden sidebar placeholder at zero width during hover expansion', async () => {
    const host = document.createElement('div');
    document.body.append(host);

    const show = ref(true);
    const width = ref(224);
    const expandOnHovering = ref(true);
    const expandOnHover = ref(false);

    const app = createApp({
      render: () =>
        h(
          LayoutSidebar,
          {
            collapse: false,
            collapseWidth: 60,
            domVisible: true,
            expandOnHover: expandOnHover.value,
            expandOnHovering: expandOnHovering.value,
            extraWidth: 224,
            headerHeight: 0,
            show: show.value,
            showCollapseButton: false,
            showFixedButton: false,
            theme: 'dark',
            themeSub: 'dark',
            width: width.value,
          },
          { default: () => h('div', '菜单') },
        ),
    });
    app.mount(host);

    const aside = host.querySelector('aside') as HTMLElement;
    const placeholder = aside.previousElementSibling as HTMLElement;

    expect(placeholder.style.width).toBe('60px');
    expect(aside.style.width).toBe('224px');

    show.value = false;
    width.value = 0;
    await nextTick();

    expect(placeholder.style.width).toBe('0px');
    expect(aside.style.width).toBe('0px');

    app.unmount();
    host.remove();
  });
});
