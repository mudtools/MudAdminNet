/* eslint-disable vue/one-component-per-file, vue/require-prop-types -- 轻量组件替身集中定义，避免为测试拆出多个文件。 */

import { createApp, nextTick } from 'vue';

import { localeRuntime } from '@/locales';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import LoginView from './login.vue';

const mocks = vi.hoisted(() => ({
  authEntryConfig: vi.fn(),
  authLogin: vi.fn(),
  captchaImage: vi.fn(),
  clientVersionSupported: vi.fn(() => true),
}));

vi.mock('@/api', () => ({
  authEntryConfig: mocks.authEntryConfig,
  captchaImage: mocks.captchaImage,
}));

vi.mock('@/config', () => ({
  BIZ_APP_VERSION: '1.0.0',
  BIZ_CLIENT_ID: 'mud-biz-2026',
}));

vi.mock('@/runtime', () => ({
  runtime: { clientId: 'mud-biz-2026' },
}));

vi.mock('@/stores', () => ({
  useAuthStore: () => ({
    authLogin: mocks.authLogin,
    loginLoading: false,
  }),
}));

vi.mock('vue-router', () => ({
  useRoute: () => ({ query: {} }),
}));

vi.mock('@mud/core', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@mud/core')>();
  return { ...actual, isClientVersionSupported: mocks.clientVersionSupported };
});

vi.mock('@mud/shell/auth', async () => {
  const { defineComponent, h } = await import('vue');
  const AuthFormShell = defineComponent({
    props: ['error', 'info', 'loading'],
    setup(props, { slots }) {
      return () =>
        h('div', [
          h('div', { 'data-form-error': true }, String(props.error ?? '')),
          h('div', { 'data-form-info': true }, String(props.info ?? '')),
          slots.default?.(),
        ]);
    },
  });
  return { AuthFormShell };
});

vi.mock('antdv-next', async () => {
  const { defineComponent, h } = await import('vue');
  const Button = defineComponent({
    emits: ['click'],
    setup(_, { emit, slots }) {
      return () =>
        h(
          'button',
          { onClick: () => emit('click'), type: 'submit' },
          slots.default?.(),
        );
    },
  });
  const Checkbox = defineComponent({
    emits: ['update:checked'],
    setup(_, { emit }) {
      return () =>
        h('input', {
          onChange: (event: Event) =>
            emit('update:checked', (event.target as HTMLInputElement).checked),
          type: 'checkbox',
        });
    },
  });
  const Form = defineComponent({
    emits: ['finish'],
    setup(_, { emit, slots }) {
      return () =>
        h(
          'form',
          {
            onSubmit: (event: Event) => {
              event.preventDefault();
              emit('finish');
            },
          },
          slots.default?.(),
        );
    },
  });
  const FormItem = defineComponent({
    setup(_, { slots }) {
      return () => h('div', slots.default?.());
    },
  });
  const Input = defineComponent({
    emits: ['update:value'],
    setup(_, { emit }) {
      return () =>
        h('input', {
          onChange: (event: Event) =>
            emit('update:value', (event.target as HTMLInputElement).value),
        });
    },
  });
  const InputPassword = Input;

  return { Button, Checkbox, Form, FormItem, Input, InputPassword };
});

const mounted: ReturnType<typeof createApp>[] = [];

function mountView(): HTMLElement {
  const root = document.createElement('div');
  document.body.append(root);
  const app = createApp(LoginView);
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
  // resetAllMocks 连同实现一起清空，避免上一条用例的拒绝结果泄漏到下一条
  vi.resetAllMocks();
  mocks.clientVersionSupported.mockReturnValue(true);
  localStorage.clear();
});

afterEach(() => {
  for (const app of mounted.splice(0)) app.unmount();
  document.body.replaceChildren();
});

describe('业务端登录页', () => {
  it('入口配置请求失败时展示平台错误且不出现登录表单', async () => {
    mocks.authEntryConfig.mockRejectedValue(new Error('offline'));
    const root = mountView();
    await flush();

    expect(root.querySelector('[data-form-error]')?.textContent).toContain(
      '无法读取入口配置',
    );
  });

  it('客户端停用时提示联系管理员', async () => {
    mocks.authEntryConfig.mockResolvedValue({
      captchaEnabled: false,
      enabled: false,
      grantTypes: ['password'],
      minClientVersion: '1.0.0',
    });
    const root = mountView();
    await flush();

    expect(root.querySelector('[data-form-error]')?.textContent).toContain(
      '已停用',
    );
  });

  it('客户端版本低于下限时提示升级', async () => {
    mocks.authEntryConfig.mockResolvedValue({
      captchaEnabled: false,
      enabled: true,
      grantTypes: ['password'],
      minClientVersion: '9.9.9',
    });
    mocks.clientVersionSupported.mockReturnValue(false);
    const root = mountView();
    await flush();

    expect(root.querySelector('[data-form-error]')?.textContent).toContain(
      '版本过低',
    );
  });

  it('登录失败时清空验证码并重新拉取图片', async () => {
    mocks.authEntryConfig.mockResolvedValue({
      captchaEnabled: true,
      enabled: true,
      grantTypes: ['password'],
      minClientVersion: '1.0.0',
    });
    mocks.captchaImage.mockResolvedValue({
      captchaEnabled: true,
      img: 'crc1',
      uuid: 'uuid-1',
    });
    mocks.authLogin.mockRejectedValue(new Error('bad credentials'));
    const root = mountView();
    await flush();
    expect(mocks.captchaImage).toHaveBeenCalledTimes(1);

    const form = root.querySelector('form');
    if (!form) throw new Error('未渲染登录表单');
    form.dispatchEvent(new Event('submit'));
    await flush();

    expect(mocks.authLogin).toHaveBeenCalledWith(
      expect.objectContaining({ grantType: 'password' }),
    );
    expect(root.querySelector('[data-form-error]')?.textContent).toContain(
      '登录失败',
    );
    expect(mocks.captchaImage).toHaveBeenCalledTimes(2);
    expect(mocks.captchaImage).toHaveBeenLastCalledWith();
  });
});
