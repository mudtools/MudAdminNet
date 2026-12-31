import { createApp } from 'vue';

import MudSearchBar from '@/components/MudSearchBar.vue';
import { afterEach, describe, expect, it, vi } from 'vitest';

vi.mock('@/adapters/mobile-ui', async () => {
  const { defineComponent, h } = await import('vue');
  return {
    Icon: defineComponent({ render: () => h('span') }),
  };
});

const apps: ReturnType<typeof createApp>[] = [];

afterEach(() => {
  for (const app of apps.splice(0)) app.unmount();
  document.body.replaceChildren();
});

function mountSearchBar(modelValue = '') {
  const onUpdate = vi.fn();
  const onSearch = vi.fn();
  const root = document.createElement('div');
  document.body.append(root);
  const app = createApp(MudSearchBar, {
    modelValue,
    'onUpdate:modelValue': onUpdate,
    onSearch,
  });
  app.config.globalProperties.$t = (key: string) => key;
  app.mount(root);
  apps.push(app);
  return { onSearch, onUpdate, root };
}

describe('MudSearchBar', () => {
  it('输入时回传最新值，回车按输入框当前值触发检索', () => {
    const { onSearch, onUpdate, root } = mountSearchBar('');
    const input = root.querySelector('input');
    if (!input) throw new Error('缺少搜索输入框');

    input.value = '审批';
    input.dispatchEvent(new Event('input'));
    expect(onUpdate).toHaveBeenCalledWith('审批');

    // 父级尚未把新值回流为 prop 时，回车也必须带回用户刚输入的内容
    input.dispatchEvent(
      new KeyboardEvent('keydown', {
        bubbles: true,
        cancelable: true,
        key: 'Enter',
      }),
    );
    expect(onSearch).toHaveBeenCalledWith('审批');
  });

  it('有内容时展示清空按钮并回传空串，空内容不渲染清空按钮', () => {
    const empty = mountSearchBar('');
    expect(empty.root.querySelector('.mud-search-bar__clear')).toBeNull();

    const filled = mountSearchBar('abc');
    const clear = filled.root.querySelector('.mud-search-bar__clear');
    if (!clear) throw new Error('缺少清空按钮');
    clear.dispatchEvent(new Event('click'));
    expect(filled.onUpdate).toHaveBeenCalledWith('');
  });
});
