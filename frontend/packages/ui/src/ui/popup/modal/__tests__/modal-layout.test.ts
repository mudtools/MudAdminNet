import type { ExtendedModalApi } from '../modal';

import { mount } from '@vue/test-utils';
import { nextTick, ref } from 'vue';
import { createI18n } from 'vue-i18n';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import VbenModal from '../modal.vue';

// modal.vue 通过 useI18n 取按钮文案，测试环境需要安装一个最小 i18n 实例
const i18n = createI18n({
  legacy: false,
  locale: 'zh-CN',
  messages: { 'zh-CN': {} },
  missingWarn: false,
});

function createModalApi(initial: Record<string, unknown> = {}) {
  const state = ref<Record<string, unknown>>({
    footer: false,
    fullscreen: false,
    isOpen: true,
    ...initial,
  });
  const api = {
    close: vi.fn(),
    getData: () => ({}),
    onClosed: vi.fn(),
    onOpened: vi.fn(),
    setData: vi.fn(),
    setState: vi.fn((next: unknown) => {
      state.value = (
        typeof next === 'function'
          ? (
              next as (prev: Record<string, unknown>) => Record<string, unknown>
            )(state.value)
          : { ...state.value, ...(next as Record<string, unknown>) }
      ) as Record<string, unknown>;
      return api;
    }),
    useStore: () => state,
  };
  return { api, state };
}

function mountModal(initial?: Record<string, unknown>) {
  const { api, state } = createModalApi(initial);
  const wrapper = mount(VbenModal, {
    attachTo: document.body,
    global: { plugins: [i18n] },
    props: { modalApi: api as unknown as ExtendedModalApi },
    slots: { default: '<div class="modal-slot-content">内容</div>' },
  });
  return { state, wrapper };
}

function query<T extends HTMLElement>(selector: string) {
  return document.body.querySelector(selector) as HTMLElement & T;
}

describe('弹窗内容区高度分配', () => {
  beforeEach(() => {
    vi.clearAllMocks();
  });

  it('非全屏保持既有滚动上限，内容区不强制占满高度', async () => {
    const { wrapper } = mountModal();
    await nextTick();
    await nextTick();

    expect(getComputedStyle(query('.ant-modal-container')).display).not.toBe(
      'flex',
    );
    expect(query('.vben-modal-content').className).not.toContain('h-full');
    expect(query('.ant-spin-container').className).not.toContain('h-full');

    wrapper.unmount();
  });

  it('全屏时容器为 100vh 纵向 flex，内容区与 Spin 包裹层撑满剩余高度', async () => {
    const { state, wrapper } = mountModal();
    await nextTick();
    await nextTick();

    state.value = { ...state.value, fullscreen: true };
    await nextTick();
    await nextTick();

    // 全屏布局挂在 ant-modal-container 上（antdv-next 的内容容器类名）
    const containerStyle = getComputedStyle(query('.ant-modal-container'));
    expect(containerStyle.display).toBe('flex');
    expect(containerStyle.flexDirection).toBe('column');
    expect(containerStyle.height).toBe(`${window.innerHeight}px`);

    const bodyStyle = getComputedStyle(query('.ant-modal-body'));
    expect(bodyStyle.flexGrow).toBe('1');
    expect(Number.parseFloat(bodyStyle.minHeight)).toBe(0);

    expect(query('.vben-modal-content').className).toContain('h-full');
    expect(query('.ant-spin').className).toContain('h-full');
    expect(query('.ant-spin-container').className).toContain('h-full');

    // 全屏不再用 100vh 撑内容区，避免内容高度超出视口后整体滚动
    const contentBox = query('.vben-modal-content')
      .parentElement as HTMLElement;
    expect(contentBox.className).toContain('h-full');
    expect(contentBox.className).not.toContain('h-[100vh]');

    wrapper.unmount();
  });

  it('全屏切换后广播 resize，让第三方预览器重新测量容器尺寸', async () => {
    const { state, wrapper } = mountModal();
    await nextTick();

    const onResize = vi.fn();
    window.addEventListener('resize', onResize);
    state.value = { ...state.value, fullscreen: true };
    await new Promise((resolve) => setTimeout(resolve, 60));
    window.removeEventListener('resize', onResize);

    expect(onResize).toHaveBeenCalled();

    wrapper.unmount();
  });
});
