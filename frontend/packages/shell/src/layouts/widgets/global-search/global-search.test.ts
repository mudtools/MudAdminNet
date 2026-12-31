/* eslint-disable vue/one-component-per-file -- 测试仅替换搜索弹窗外围依赖。 */
import { createApp, nextTick } from 'vue';

import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import GlobalSearch from './global-search.vue';

const modalState = vi.hoisted(() => ({
  closeCalls: 0,
  isOpen: false,
  openCalls: 0,
}));

vi.mock('@mud/foundation', () => ({
  isWindowsOs: () => true,
}));

vi.mock('@mud/ui/icons', async () => {
  const { defineComponent, h } = await import('vue');
  const Icon = defineComponent({
    setup() {
      return () => h('span', { 'aria-hidden': 'true' });
    },
  });
  return {
    ArrowDown: Icon,
    ArrowUp: Icon,
    CornerDownLeft: Icon,
    Search: Icon,
  };
});

vi.mock('@mud/ui/locales', () => ({
  useI18n: () => ({ t: (key: string) => key }),
}));

vi.mock('@mud/ui/popup', async () => {
  const { defineComponent, h, ref } = await import('vue');
  const open = ref(modalState.isOpen);
  const modalApi = {
    close() {
      modalState.closeCalls += 1;
      modalState.isOpen = false;
      open.value = false;
    },
    open() {
      modalState.openCalls += 1;
      modalState.isOpen = true;
      open.value = true;
    },
    useStore: () => open,
  };
  const Modal = defineComponent({
    setup(_props, { slots }) {
      return () =>
        h('div', { role: 'dialog' }, [
          slots.title?.(),
          slots.default?.(),
          slots.footer?.(),
        ]);
    },
  });
  return {
    useVbenModal: () => [Modal, modalApi],
  };
});

vi.mock('./search-panel.vue', async () => {
  const { defineComponent, h } = await import('vue');
  return {
    default: defineComponent({
      setup() {
        return () => h('div');
      },
    }),
  };
});

const apps: ReturnType<typeof createApp>[] = [];

function mountSearch() {
  const root = document.createElement('div');
  document.body.append(root);
  const app = createApp(GlobalSearch, { enableShortcutKey: false });
  app.mount(root);
  apps.push(app);
  return root;
}

beforeEach(() => {
  modalState.closeCalls = 0;
  modalState.isOpen = false;
  modalState.openCalls = 0;
});

afterEach(() => {
  for (const app of apps.splice(0)) app.unmount();
  document.body.replaceChildren();
});

describe('GlobalSearch 无障碍', () => {
  it('触发器可聚焦、保持 32px 工具栏尺寸与 dialog 展开语义', async () => {
    const root = mountSearch();
    const trigger = root.querySelector<HTMLButtonElement>(
      'button[aria-haspopup="dialog"]',
    );
    if (!trigger) throw new Error('未渲染全局搜索触发器');

    expect(trigger.type).toBe('button');
    expect(trigger.tabIndex).toBe(0);
    expect(trigger.getAttribute('aria-expanded')).toBe('false');
    expect(trigger.classList.contains('h-8')).toBe(true);
    expect(trigger.classList.contains('min-w-8')).toBe(true);
    expect(trigger.classList.contains('focus-visible:ring-2')).toBe(true);
    trigger.focus();
    expect(document.activeElement).toBe(trigger);

    trigger.click();
    await nextTick();
    await nextTick();
    expect(modalState.openCalls).toBe(1);
    expect(trigger.getAttribute('aria-expanded')).toBe('true');
    const input = document.querySelector<HTMLInputElement>(
      'input[aria-label="ui.widgets.search.titleAria"]',
    );
    expect(input).not.toBeNull();
    expect(document.activeElement).toBe(input);
    expect(input?.classList.contains('focus-visible:ring-2')).toBe(true);
    expect(input?.className).not.toContain('outline-hidden');

    trigger.click();
    await nextTick();
    expect(modalState.closeCalls).toBe(1);
    expect(trigger.getAttribute('aria-expanded')).toBe('false');
  });
});
