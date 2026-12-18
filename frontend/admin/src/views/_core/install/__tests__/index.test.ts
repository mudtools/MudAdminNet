/* eslint-disable vue/one-component-per-file, vue/require-prop-types -- 测试替身在一个文件内集中定义 */

import { flushPromises, mount } from '@vue/test-utils';
import { defineComponent, h } from 'vue';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import Install from '../index.vue';

const api = vi.hoisted(() => ({
  downloadInstallFile: vi.fn(),
  executeInstallApi: vi.fn(),
  getInstallStatusApi: vi.fn(),
  precheckInstallApi: vi.fn(),
  testInstallDatabaseApi: vi.fn(),
  testInstallRedisApi: vi.fn(),
  testInstallVectorApi: vi.fn(),
  verifyInstallTokenApi: vi.fn(),
}));

const guard = vi.hoisted(() => ({ invalidateInstallStatusCache: vi.fn() }));
const router = vi.hoisted(() => ({ replace: vi.fn() }));

vi.mock('@/api/install', () => ({
  downloadInstallFile: (...args: unknown[]) => api.downloadInstallFile(...args),
  executeInstallApi: (...args: unknown[]) => api.executeInstallApi(...args),
  getInstallStatusApi: (...args: unknown[]) => api.getInstallStatusApi(...args),
  precheckInstallApi: (...args: unknown[]) => api.precheckInstallApi(...args),
  testInstallDatabaseApi: (...args: unknown[]) =>
    api.testInstallDatabaseApi(...args),
  testInstallRedisApi: (...args: unknown[]) => api.testInstallRedisApi(...args),
  testInstallVectorApi: (...args: unknown[]) =>
    api.testInstallVectorApi(...args),
  verifyInstallTokenApi: (...args: unknown[]) =>
    api.verifyInstallTokenApi(...args),
}));

vi.mock('@/router/guard', () => ({
  invalidateInstallStatusCache: (...args: unknown[]) =>
    guard.invalidateInstallStatusCache(...args),
}));

vi.mock('vue-router', () => ({
  useRouter: () => router,
}));

vi.mock('@mud/foundation', () => ({ LOGIN_PATH: '/login' }));

vi.mock('@mud/core/branding', () => ({ BRAND_NAME: 'MudAdmin' }));

vi.mock('@mud/ui/locales', () => ({
  useI18n: () => ({
    t: (key: string, params?: Record<string, unknown>) =>
      key.includes('clockSkew') ? `偏差 ${String(params?.minutes)} 分钟` : key,
  }),
}));

vi.mock('@antdv-next/icons', async () => {
  const { defineComponent } = await import('vue');
  const IconStub = defineComponent({
    name: 'IconStub',
    setup: () => () => h('span', { class: 'icon-stub' }),
  });
  return new Proxy(
    {},
    {
      get: () => IconStub,
      has: () => true,
    },
  );
});

function antdStub(name: string, extraProps: string[] = []) {
  return defineComponent({
    name,
    props: ['disabled', 'loading', 'value', 'checked', ...extraProps],
    emits: ['click', 'update:value', 'update:checked', 'press-enter'],
    setup(props: any, { emit, slots }) {
      return () =>
        h('div', { class: `stub-${name}` }, [
          h(
            'button',
            {
              class: `${name}-btn`,
              disabled: props.disabled,
              onClick: () => emit('click'),
            },
            slots.default?.(),
          ),
          name === 'RadioGroup'
            ? (props as any).options?.map((option: any) =>
                h('span', { class: 'radio-option' }, option.label),
              )
            : null,
        ]);
    },
  });
}

vi.mock('antdv-next', () => ({
  Button: antdStub('Button'),
  Checkbox: antdStub('Checkbox'),
  Input: antdStub('Input'),
  InputPassword: antdStub('InputPassword'),
  RadioGroup: antdStub('RadioGroup', ['options']),
}));

function statusResponse(overrides: Record<string, unknown> = {}) {
  return {
    configWritable: true,
    currentConfigAvailable: false,
    locked: false,
    mode: 'single',
    requiresRestart: false,
    status: 'notInstalled',
    steps: [],
    tokenRequired: false,
    tokenVerified: false,
    ...overrides,
  };
}

async function mountInstall() {
  const wrapper = mount(Install, { attachTo: document.body });
  await flushPromises();
  return wrapper;
}

describe('install/index.vue', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    (window as any).message = {
      error: vi.fn(),
      success: vi.fn(),
      warning: vi.fn(),
    };
    api.getInstallStatusApi.mockResolvedValue(statusResponse());
    api.precheckInstallApi.mockResolvedValue({
      configWritable: true,
      items: [],
      mode: 'single',
      serverTime: new Date().toISOString(),
      tokenRequired: false,
      tokenVerified: false,
    });
  });

  it('未安装时装配向导壳与第一步数据库表单', async () => {
    const wrapper = await mountInstall();

    expect(wrapper.text()).toContain(
      'pages.core.install.nav.stepTitleDatabase',
    );
    expect(wrapper.text()).toContain('MySQL');
    expect(wrapper.text()).toContain('PostgreSQL');
    expect(wrapper.find('.stub-Input').exists()).toBe(true);
  });

  it('第一步连接测试通过后可以进入向量存储步骤', async () => {
    api.testInstallDatabaseApi.mockResolvedValue({
      message: 'ok',
      success: true,
    });
    const wrapper = await mountInstall();

    // 未测试时主按钮禁用
    expect(
      wrapper.find('.wizard-actions .Button-btn').attributes('disabled'),
    ).toBeDefined();

    await wrapper.find('.test-row .Button-btn').trigger('click');
    await flushPromises();

    expect(api.testInstallDatabaseApi).toHaveBeenCalled();
    expect(
      wrapper.find('.wizard-actions .Button-btn').attributes('disabled'),
    ).toBeUndefined();

    await wrapper.find('.wizard-actions .Button-btn').trigger('click');
    await flushPromises();

    expect(wrapper.text()).toContain('pages.core.install.vector.title');
  });

  it('向量步连通性测试必须携带第 1 步填写的数据库连接', async () => {
    api.testInstallDatabaseApi.mockResolvedValue({
      message: 'ok',
      success: true,
    });
    api.testInstallVectorApi.mockResolvedValue({
      extensionDetected: false,
      message: 'ok',
      provider: 'BuiltIn',
      success: true,
    });
    const wrapper = await mountInstall();

    // 完成数据库步：测试通过后进入向量步
    await wrapper.find('.test-row .Button-btn').trigger('click');
    await flushPromises();
    await wrapper.find('.wizard-actions .Button-btn').trigger('click');
    await flushPromises();

    expect(wrapper.text()).toContain('pages.core.install.vector.title');

    // 向量步点击连通性测试：手工模式下必须带上数据库与向量配置，而不是被漏成 undefined
    await wrapper.find('.test-row .Button-btn').trigger('click');
    await flushPromises();

    expect(api.testInstallVectorApi).toHaveBeenCalledTimes(1);
    const body = api.testInstallVectorApi.mock.calls[0]?.[0] as any;
    expect(body.database).toBeDefined();
    expect(body.database.provider).toBe('mysql');
    expect(body.vectorStore).toBeDefined();
  });

  it('令牌门优先于向导展示', async () => {
    api.getInstallStatusApi.mockResolvedValue(
      statusResponse({ tokenRequired: true }),
    );
    const wrapper = await mountInstall();

    expect(wrapper.text()).toContain('pages.core.install.token.title');
    expect(wrapper.text()).not.toContain(
      'pages.core.install.nav.stepTitleDatabase',
    );
  });

  it('已安装时展示完成面板并可跳转登录', async () => {
    api.getInstallStatusApi.mockResolvedValue(
      statusResponse({
        adminUserName: 'admin',
        demoData: false,
        status: 'installed',
      }),
    );
    const wrapper = await mountInstall();

    expect(wrapper.text()).toContain('pages.core.install.complete.title');
    const loginButton = wrapper.findAll('.complete-actions .Button-btn')[0];
    await loginButton?.trigger('click');

    expect(guard.invalidateInstallStatusCache).toHaveBeenCalled();
    expect(router.replace).toHaveBeenCalledWith('/login');
  });
});
