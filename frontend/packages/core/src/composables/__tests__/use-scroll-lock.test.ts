import { createApp, defineComponent, h } from 'vue';

import { afterEach, describe, expect, it, vi } from 'vitest';

import { SCROLL_FIXED_CLASS, useScrollLock } from '../use-scroll-lock';

vi.mock('@mud/foundation', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@mud/foundation')>();
  return {
    ...actual,
    getScrollbarWidth: () => 15,
    needsScrollbar: () => true,
  };
});

describe('useScrollLock', () => {
  afterEach(() => {
    document.body.innerHTML = '';
    document.body.style.paddingRight = '';
  });

  it('挂载时锁定滚动并补偿滚动条宽度，卸载时恢复', async () => {
    const fixedNode = document.createElement('div');
    fixedNode.className = SCROLL_FIXED_CLASS;
    fixedNode.style.transition = 'all 0.2s';
    document.body.append(fixedNode);

    const app = createApp(
      defineComponent({
        setup() {
          useScrollLock();
          return () => h('div');
        },
      }),
    );
    app.mount(document.createElement('div'));

    expect(document.body.style.paddingRight).toBe('15px');
    expect(fixedNode.style.paddingRight).toBe('15px');
    expect(fixedNode.style.transition).toBe('none');

    app.unmount();
    expect(document.body.style.paddingRight).toBe('');
    expect(fixedNode.style.paddingRight).toBe('');
    await new Promise((resolve) => setTimeout(resolve, 20));
    expect(fixedNode.style.transition).toBe('all 0.2s');
  });
});
