/* eslint-disable vue/one-component-per-file -- 测试仅替换按钮适配器与图标。 */
import { createApp, defineComponent, h } from 'vue';

import { afterEach, describe, expect, it, vi } from 'vitest';

import Fallback from './fallback.vue';

const mocks = vi.hoisted(() => ({
  push: vi.fn(),
  query: {} as Record<string, unknown>,
  replace: vi.fn(),
}));

vi.mock('vue-router', () => ({
  useRoute: () => ({ query: mocks.query }),
  useRouter: () => ({ push: mocks.push, replace: mocks.replace }),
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

function mountFallback(showBack?: boolean, status: '404' | '500' = '404') {
  const root = document.createElement('div');
  document.body.append(root);
  const app = createApp(Fallback, {
    image: '/fallback.svg',
    showBack,
    status,
  });
  app.mount(root);
  apps.push(app);
  return root;
}

afterEach(() => {
  for (const app of apps.splice(0)) app.unmount();
  document.body.replaceChildren();
  mocks.query = {};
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

describe('Fallback 重试操作', () => {
  function clickRefresh() {
    const root = mountFallback(false, '500');
    root.querySelector('button')?.click();
  }

  it('带 redirect 时回到出错前的页面，而不是把兜底页再渲染一遍', () => {
    // 守卫落在 500 时写入的是 encodeURIComponent 后的地址，URL 上会被再编码一层。
    mocks.query = {
      redirect: '%2Fai%2Fknowledge-documents%3FknowledgeId%3D57380711181324288',
    };

    clickRefresh();

    expect(mocks.replace).toHaveBeenCalledWith(
      '/ai/knowledge-documents?knowledgeId=57380711181324288',
    );
  });

  it('没有 redirect 时退回整页刷新', () => {
    const reload = vi.fn();
    vi.stubGlobal('location', { reload });

    clickRefresh();

    expect(reload).toHaveBeenCalled();
    expect(mocks.replace).not.toHaveBeenCalled();
    vi.unstubAllGlobals();
  });

  it('redirect 指向站外地址时不跳转', () => {
    const reload = vi.fn();
    vi.stubGlobal('location', { reload });
    mocks.query = { redirect: 'https://evil.example/steal' };

    clickRefresh();

    expect(mocks.replace).not.toHaveBeenCalled();
    expect(reload).toHaveBeenCalled();
    vi.unstubAllGlobals();
  });
});
