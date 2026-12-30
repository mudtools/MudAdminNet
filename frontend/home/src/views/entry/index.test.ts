/* eslint-disable vue/one-component-per-file, vue/require-prop-types -- 轻量组件替身集中定义，避免为测试拆出多个文件。 */

import { createApp, nextTick } from 'vue';

import { localeRuntime } from '@/locales';
import { BusinessException } from '@mud/contracts/http';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import EntryView from './index.vue';

const mocks = vi.hoisted(() => ({
  exchangeLogin: vi.fn(),
  push: vi.fn(),
  query: {} as Record<string, unknown>,
  replace: vi.fn(),
}));

vi.mock('@/stores', () => ({
  useAuthStore: () => ({ exchangeLogin: mocks.exchangeLogin }),
}));

vi.mock('vue-router', () => ({
  useRoute: () => ({ query: mocks.query }),
  useRouter: () => ({ push: mocks.push, replace: mocks.replace }),
}));

vi.mock('antdv-next', async (importOriginal) => {
  const actual = await importOriginal<typeof import('antdv-next')>();
  const { defineComponent, h } = await import('vue');
  const Button = defineComponent({
    emits: ['click'],
    setup(_, { emit, slots }) {
      return () =>
        h('button', { onClick: () => emit('click') }, slots.default?.());
    },
  });
  const Result = defineComponent({
    props: ['status', 'subTitle', 'title'],
    setup(props) {
      return () =>
        h('div', { 'data-result-status': props.status }, [
          h('div', { 'data-result-title': true }, String(props.title)),
          h('div', { 'data-result-sub-title': true }, String(props.subTitle)),
        ]);
    },
  });
  const Spin = defineComponent({
    props: ['tip'],
    setup(props) {
      return () => h('div', { 'data-spin-tip': true }, String(props.tip));
    },
  });

  return { ...actual, Button, Result, Spin };
});

const mounted: ReturnType<typeof createApp>[] = [];

function mountView(): HTMLElement {
  const root = document.createElement('div');
  document.body.append(root);
  const app = createApp(EntryView);
  app.use(localeRuntime.i18n);
  app.mount(root);
  mounted.push(app);
  return root;
}

async function flush() {
  await new Promise((resolve) => setTimeout(resolve, 0));
  await nextTick();
}

beforeEach(() => {
  vi.resetAllMocks();
  mocks.query = {};
  mocks.replace.mockResolvedValue(undefined);
  localStorage.clear();
});

afterEach(() => {
  for (const app of mounted.splice(0)) app.unmount();
  document.body.replaceChildren();
});

describe('业务端入口票据交换', () => {
  it('票据缺失或全空白时直接提示且不发起交换', async () => {
    const root = mountView();
    await flush();

    expect(mocks.exchangeLogin).not.toHaveBeenCalled();
    expect(
      root.querySelector('[data-result-sub-title]')?.textContent,
    ).toContain('入口票据缺失');
  });

  it('交换失败时展示服务端业务异常文案', async () => {
    mocks.query = { ticket: 'stale-ticket' };
    mocks.exchangeLogin.mockRejectedValue(
      new BusinessException(403, '客户端已停用'),
    );
    const root = mountView();
    await flush();

    expect(mocks.exchangeLogin).toHaveBeenCalledWith('stale-ticket', undefined);
    expect(
      root.querySelector('[data-result-sub-title]')?.textContent,
    ).toContain('客户端已停用');
  });

  it('有效票据携带设备号换票并跳转回入口页', async () => {
    mocks.query = {
      deviceId: 'device-1',
      redirect: '/dashboard',
      ticket: 'ticket-1',
    };
    mocks.exchangeLogin.mockResolvedValue(undefined);
    const root = mountView();
    await flush();

    expect(mocks.exchangeLogin).toHaveBeenCalledWith('ticket-1', 'device-1');
    expect(mocks.replace).toHaveBeenCalledWith({
      path: '/auth/entry',
      query: { redirect: '/dashboard' },
    });
    expect(root.querySelector('[data-result-status]')).toBeNull();
  });
});
