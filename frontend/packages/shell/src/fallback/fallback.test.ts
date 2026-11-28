/* eslint-disable vue/one-component-per-file -- 测试仅替换按钮适配器与图标。 */
import { createApp, defineComponent, h } from 'vue';

import { afterEach, describe, expect, it, vi } from 'vitest';

import Fallback from './fallback.vue';

const mocks = vi.hoisted(() => ({ push: vi.fn() }));

vi.mock('vue-router', () => ({
  useRouter: () => ({ push: mocks.push }),
}));

vi.mock('@mud/ui/adapter', () => ({
  VbenButton: defineComponent({
    setup(_, { slots }) {
      return () => h('button', slots.default?.());
    },
  }),
}));

vi.mock('@mud/ui/icons', () => ({
  ArrowLeft: { render: () => null },
  RotateCw: { render: () => null },
}));

vi.mock('@mud/ui/locales', () => ({
  useI18n: () => ({ t: (key: string) => key }),
}));

const apps: ReturnType<typeof createApp>[] = [];

function mountFallback(showBack?: boolean) {
  const root = document.createElement('div');
  document.body.append(root);
  const app = createApp(Fallback, {
    image: '/fallback.svg',
    showBack,
    status: '404',
  });
  app.mount(root);
  apps.push(app);
  return root;
}

afterEach(() => {
  for (const app of apps.splice(0)) app.unmount();
  document.body.replaceChildren();
  vi.clearAllMocks();
});

describe('Fallback 返回首页操作', () => {
  it('404 默认展示返回首页按钮', () => {
    const root = mountFallback();

    expect(root.querySelector('button')?.textContent?.trim()).toBe(
      'common.backToHome',
    );
  });

  it('showBack 为 false 时隐藏返回首页按钮', () => {
    const root = mountFallback(false);

    expect(root.querySelector('button')).toBeNull();
  });
});
