/* eslint-disable vue/one-component-per-file -- 测试仅替换锁屏表单、适配器与注入依赖。 */
import { createApp, h, nextTick } from 'vue';

import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import LockScreen from './lock-screen.vue';

const mocks = vi.hoisted(() => ({
  lockScreenPassword: { value: undefined as string | undefined },
  setFields: vi.fn(),
  unlockScreen: vi.fn(),
  validate: vi.fn(),
}));

vi.mock('@mud/core/composables', () => ({
  useScrollLock: vi.fn(),
}));

vi.mock('@mud/ui/adapter', async () => {
  const { defineComponent, h } = await import('vue');
  return {
    VbenAvatar: defineComponent({
      setup(_props, { attrs }) {
        return () => h('img', { alt: attrs.alt, src: attrs.src });
      },
    }),
    VbenButton: defineComponent({
      setup(_props, { slots }) {
        return () => h('button', { type: 'button' }, slots.default?.());
      },
    }),
  };
});

vi.mock('@mud/ui/icons', async () => {
  const { defineComponent, h } = await import('vue');
  return {
    LockKeyhole: defineComponent({
      setup() {
        return () => h('span', { 'aria-hidden': 'true' });
      },
    }),
  };
});

vi.mock('@mud/ui/locales', async () => {
  const { ref } = await import('vue');
  return {
    useI18n: () => ({
      locale: ref('zh-CN'),
      t: (key: string) => key,
    }),
  };
});

vi.mock('@vueuse/core', async () => {
  const { computed, ref } = await import('vue');
  const formats: Record<string, string> = {
    A: 'AM',
    HH: '08',
    YYYY: '2026-11-27 Friday',
    mm: '05',
  };
  return {
    useDateFormat: (_date: unknown, format: string) =>
      computed(() => formats[format] ?? ''),
    useNow: () => ref(new Date('2026-11-27T08:05:00Z')),
  };
});

vi.mock('pinia', () => ({
  storeToRefs: (store: { lockScreenPassword: unknown }) => ({
    lockScreenPassword: store.lockScreenPassword,
  }),
}));

vi.mock('../../../context', () => ({
  useShell: () => ({
    useAccessStore: () => ({
      lockScreenPassword: mocks.lockScreenPassword,
      unlockScreen: mocks.unlockScreen,
    }),
  }),
}));

vi.mock('antdv-next', async () => {
  const { defineComponent, h, ref } = await import('vue');
  const errors = ref<Record<string, string[]>>({});
  const Form = defineComponent({
    setup(_props, { expose, slots }) {
      errors.value = {};
      expose({
        resetFields: () => {
          errors.value = {};
        },
        setFields: (fields: Array<{ errors: string[]; name: string }>) => {
          mocks.setFields(fields);
          errors.value = Object.fromEntries(
            fields.map((field) => [field.name, field.errors]),
          );
        },
        validate: mocks.validate,
      });
      return () => h('form', slots.default?.());
    },
  });
  const FormItem = defineComponent({
    props: { name: { default: undefined, type: String } },
    setup(props, { slots }) {
      return () =>
        h('div', [
          slots.default?.(),
          ...(errors.value[props.name ?? ''] ?? []).map((error) =>
            h('div', { 'data-field-error': props.name }, error),
          ),
        ]);
    },
  });
  const InputPassword = defineComponent({
    props: { value: { default: undefined, type: String } },
    emits: ['update:value'],
    setup(props, { emit }) {
      return () =>
        h('input', {
          name: 'password',
          onInput: (event: Event) =>
            emit('update:value', (event.target as HTMLInputElement).value),
          type: 'password',
          value: props.value,
        });
    },
  });
  return { Form, FormItem, InputPassword };
});

const apps: ReturnType<typeof createApp>[] = [];

function mountLockScreen() {
  const toLogin = vi.fn();
  const root = document.createElement('div');
  document.body.append(root);
  const app = createApp({
    setup() {
      return () => h(LockScreen, { onToLogin: toLogin });
    },
  });
  app.mount(root);
  apps.push(app);
  return { root, toLogin };
}

async function openUnlockForm(root: HTMLElement) {
  const trigger = [...root.querySelectorAll('div')].find(
    (element) => element.textContent?.trim() === 'ui.widgets.lockScreen.unlock',
  );
  if (!trigger) throw new Error('未渲染解锁入口');
  trigger.click();
  await nextTick();
  await nextTick();
}

async function enterPassword(root: HTMLElement, password: string) {
  const input = root.querySelector<HTMLInputElement>('input[name="password"]');
  if (!input) throw new Error('未渲染锁屏密码输入框');
  input.value = password;
  input.dispatchEvent(new Event('input', { bubbles: true }));
  await nextTick();
}

async function submitPassword(root: HTMLElement) {
  const button = [...root.querySelectorAll<HTMLButtonElement>('button')].find(
    (element) => element.textContent?.trim() === 'ui.widgets.lockScreen.entry',
  );
  if (!button) throw new Error('未渲染解锁按钮');
  button.click();
  await nextTick();
  await Promise.resolve();
  await nextTick();
}

beforeEach(() => {
  vi.clearAllMocks();
  mocks.lockScreenPassword.value = 'correct-password';
  mocks.validate.mockResolvedValue(undefined);
});

afterEach(() => {
  for (const app of apps.splice(0)) app.unmount();
  document.body.replaceChildren();
});

describe('LockScreen', () => {
  it('密码正确并通过校验后调用 unlockScreen', async () => {
    const { root } = mountLockScreen();
    await openUnlockForm(root);
    await enterPassword(root, 'correct-password');
    await submitPassword(root);

    expect(mocks.validate).toHaveBeenCalledTimes(1);
    expect(mocks.unlockScreen).toHaveBeenCalledTimes(1);
    expect(mocks.setFields).not.toHaveBeenCalled();
  });

  it('密码错误时显示字段错误且不调用 unlockScreen', async () => {
    const { root } = mountLockScreen();
    await openUnlockForm(root);
    await enterPassword(root, 'wrong-password');
    await submitPassword(root);

    expect(mocks.setFields).toHaveBeenCalledWith([
      { errors: ['authentication.passwordErrorTip'], name: 'password' },
    ]);
    expect(
      root.querySelector('[data-field-error="password"]')?.textContent,
    ).toBe('authentication.passwordErrorTip');
    expect(mocks.unlockScreen).not.toHaveBeenCalled();
  });

  it('点击返回登录时抛出 toLogin 且不解锁', async () => {
    const { root, toLogin } = mountLockScreen();
    await openUnlockForm(root);
    const button = [...root.querySelectorAll<HTMLButtonElement>('button')].find(
      (element) =>
        element.textContent?.trim() === 'ui.widgets.lockScreen.backToLogin',
    );
    if (!button) throw new Error('未渲染返回登录按钮');
    button.click();
    await nextTick();

    expect(toLogin).toHaveBeenCalledTimes(1);
    expect(mocks.unlockScreen).not.toHaveBeenCalled();
  });
});
