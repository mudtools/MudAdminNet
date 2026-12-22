/* eslint-disable vue/one-component-per-file, vue/require-prop-types -- 测试替身集中定义，避免拆出无业务意义的组件文件。 */

import { createApp, nextTick } from 'vue';

import { getPreferenceManager } from '@/core/preferences';
import LoginView from '@/views/auth/LoginView.vue';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

const mocks = vi.hoisted(() => ({
  captcha: vi.fn(),
  login: vi.fn(),
  replace: vi.fn(),
}));

vi.mock('@/adapters/mobile-ui', async () => {
  const { defineComponent, h } = await import('vue');
  const Slot = defineComponent({
    setup(_, { slots }) {
      return () => h('div', slots.default?.());
    },
  });
  const Field = defineComponent({
    props: ['label', 'modelValue'],
    emits: ['update:modelValue'],
    setup:
      (props, { emit }) =>
      () =>
        h('input', {
          'aria-label': props.label,
          value: props.modelValue,
          onInput: (event: Event) =>
            emit('update:modelValue', (event.target as HTMLInputElement).value),
        }),
  });
  const Form = defineComponent({
    emits: ['submit'],
    setup(_, { emit, slots }) {
      return () =>
        h(
          'form',
          {
            onSubmit: (event: Event) => {
              event.preventDefault();
              emit('submit');
            },
          },
          slots.default?.(),
        );
    },
  });
  const Button = defineComponent({
    setup(_, { slots }) {
      return () => h('button', { type: 'submit' }, slots.default?.());
    },
  });
  return {
    Button,
    Checkbox: Slot,
    Field,
    Form,
    Icon: Slot,
    showToast: vi.fn(),
  };
});

vi.mock('@/utils/inject', () => ({
  useMobileApi: () => ({ captcha: mocks.captcha }),
  useNetwork: () => ({ online: true }),
  useSession: () => ({
    login: mocks.login,
    loginExpired: false,
    loginLoading: false,
  }),
}));

vi.mock('vue-router', () => ({
  useRoute: () => ({ query: {} }),
  useRouter: () => ({ replace: mocks.replace }),
}));

const mounted: ReturnType<typeof createApp>[] = [];

async function flush() {
  await new Promise((resolve) => setTimeout(resolve, 0));
  await nextTick();
}

beforeEach(() => {
  vi.resetAllMocks();
  mocks.captcha.mockResolvedValue({ captchaEnabled: false });
  mocks.login.mockResolvedValue(undefined);
});

afterEach(() => {
  for (const app of mounted.splice(0)) app.unmount();
  document.body.replaceChildren();
  getPreferenceManager().updatePreferences({ app: { locale: 'zh-CN' } });
});

describe('移动端登录表单', () => {
  it('Vant 无事件载荷的 submit 仍调用登录且不触发 prevent 修饰异常', async () => {
    const root = document.createElement('div');
    document.body.append(root);
    const app = createApp(LoginView);
    app.mount(root);
    mounted.push(app);
    await flush();

    const username = root.querySelector<HTMLInputElement>(
      'input[aria-label="用户名"]',
    );
    const password = root.querySelector<HTMLInputElement>(
      'input[aria-label="密码"]',
    );
    if (!username || !password) throw new Error('登录表单未渲染输入项');
    username.value = 'mobile-user';
    username.dispatchEvent(new Event('input', { bubbles: true }));
    password.value = 'secret';
    password.dispatchEvent(new Event('input', { bubbles: true }));
    await nextTick();

    root
      .querySelector<HTMLFormElement>('form')
      ?.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }));
    await flush();

    expect(mocks.login).toHaveBeenCalledWith(
      {
        code: undefined,
        password: 'secret',
        username: 'mobile-user',
        uuid: undefined,
      },
      '/',
    );
  });

  it('登录前即可切换语言并写回本机偏好', async () => {
    const root = document.createElement('div');
    document.body.append(root);
    const app = createApp(LoginView);
    app.mount(root);
    mounted.push(app);
    await flush();

    const english = [...root.querySelectorAll('.mud-segmented__item')].find(
      (item) => item.textContent?.trim() === 'English',
    ) as HTMLButtonElement | undefined;
    if (!english) throw new Error('登录页未渲染语言切换入口');
    english.click();
    await flush();

    expect(getPreferenceManager().getPreferences().app.locale).toBe('en-US');
    expect(english.getAttribute('aria-selected')).toBe('true');
  });
});
