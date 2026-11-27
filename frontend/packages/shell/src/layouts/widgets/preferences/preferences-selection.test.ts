/* eslint-disable vue/one-component-per-file -- 测试仅替换图标、提示与开关外围依赖。 */
import type { Component } from 'vue';

import { createApp, h, nextTick, ref } from 'vue';

import { afterEach, describe, expect, it, vi } from 'vitest';

import PreferenceAnimation from './blocks/general/animation.vue';
import PreferenceLayoutContent from './blocks/layout/content.vue';
import PreferenceLayout from './blocks/layout/layout.vue';
import PreferenceTheme from './blocks/theme/theme.vue';

vi.mock('@mud/core/preferences', async () => {
  const { ref } = await import('vue');
  const layout = ref('sidebar-nav');
  return {
    usePreferences: () => ({ layout }),
  };
});

vi.mock('@mud/ui/adapter', async () => {
  const { defineComponent } = await import('vue');
  return {
    VbenTooltip: defineComponent({
      inheritAttrs: false,
      setup(_props, { slots }) {
        return () => slots.trigger?.();
      },
    }),
  };
});

vi.mock('@mud/ui/icons', async () => {
  const { defineComponent, h } = await import('vue');
  const Icon = defineComponent({
    setup() {
      return () => h('span', { 'aria-hidden': 'true' });
    },
  });
  return {
    CircleHelp: Icon,
    MoonStar: Icon,
    Sun: Icon,
    SunMoon: Icon,
  };
});

vi.mock('@mud/ui/locales', () => ({
  useI18n: () => ({ t: (key: string) => key }),
}));

vi.mock('antdv-next', async () => {
  const { defineComponent, h } = await import('vue');
  return {
    Switch: defineComponent({
      props: { checked: Boolean },
      emits: ['update:checked'],
      setup(props, { emit }) {
        return () =>
          h('button', {
            'aria-checked': String(props.checked),
            onClick: () => emit('update:checked', !props.checked),
            role: 'switch',
            type: 'button',
          });
      },
    }),
  };
});

const apps: ReturnType<typeof createApp>[] = [];

function mountRoot(render: () => unknown) {
  const root = document.createElement('div');
  document.body.append(root);
  const app = createApp({
    setup() {
      return () => render();
    },
  });
  app.mount(root);
  apps.push(app);
  return root;
}

function mountModel(
  component: Component,
  initial: string,
  extraProps: Record<string, unknown> = {},
) {
  const model = ref(initial);
  const update = vi.fn();
  const root = mountRoot(() =>
    h(component, {
      ...extraProps,
      modelValue: model.value,
      'onUpdate:modelValue': (value: unknown) => {
        model.value = String(value);
        update(value);
      },
    }),
  );
  return { root, update };
}

function selectedButtons(root: HTMLElement) {
  return [...root.querySelectorAll<HTMLButtonElement>('button[aria-pressed]')];
}

function expectKeyboardAffordance(button?: HTMLButtonElement) {
  if (!button) throw new Error('未渲染偏好选择按钮');
  expect(button.type).toBe('button');
  expect(button.tabIndex).toBe(0);
  expect(button.classList.contains('min-h-11')).toBe(true);
  expect(button.classList.contains('focus-visible:outline-2')).toBe(true);
  button.focus();
  expect(document.activeElement).toBe(button);
}

afterEach(() => {
  for (const app of apps.splice(0)) app.unmount();
  document.body.replaceChildren();
});

describe('偏好选择无障碍', () => {
  it('布局预设可聚焦、可键盘激活并暴露 aria-pressed', async () => {
    const { root, update } = mountModel(PreferenceLayout, 'sidebar-nav');
    const buttons = selectedButtons(root);
    expect(buttons).toHaveLength(7);
    expect(buttons[0]?.getAttribute('aria-pressed')).toBe('true');
    expectKeyboardAffordance(buttons[0]);

    buttons[1]?.click();
    await nextTick();
    expect(update).toHaveBeenCalledWith('sidebar-mixed-nav');
    expect(buttons[0]?.getAttribute('aria-pressed')).toBe('false');
    expect(buttons[1]?.getAttribute('aria-pressed')).toBe('true');
  });

  it('内容宽度预设保留原生按钮与选中语义', async () => {
    const { root, update } = mountModel(PreferenceLayoutContent, 'wide');
    const buttons = selectedButtons(root);
    expect(buttons).toHaveLength(2);
    expectKeyboardAffordance(buttons[0]);

    buttons[1]?.click();
    await nextTick();
    expect(update).toHaveBeenCalledWith('compact');
    expect(buttons[1]?.getAttribute('aria-pressed')).toBe('true');
  });

  it('浅色、深色与跟随系统预设可聚焦并同步选中态', async () => {
    const { root, update } = mountModel(PreferenceTheme, 'light');
    const buttons = selectedButtons(root);
    expect(buttons).toHaveLength(3);
    expectKeyboardAffordance(buttons[0]);

    buttons[1]?.click();
    await nextTick();
    expect(update).toHaveBeenCalledWith('dark');
    expect(buttons[0]?.getAttribute('aria-pressed')).toBe('false');
    expect(buttons[1]?.getAttribute('aria-pressed')).toBe('true');
  });

  it('动画预设使用有名称、可聚焦的切换按钮', async () => {
    const transitionName = ref('fade');
    const update = vi.fn();
    const root = mountRoot(() =>
      h(PreferenceAnimation, {
        transitionEnable: true,
        transitionLoading: false,
        transitionName: transitionName.value,
        transitionProgress: false,
        'onUpdate:transitionName': (value: unknown) => {
          transitionName.value = String(value);
          update(value);
        },
      }),
    );
    const buttons = selectedButtons(root);
    expect(buttons).toHaveLength(4);
    expect(buttons[0]?.getAttribute('aria-label')).toBe('fade');
    expectKeyboardAffordance(buttons[0]);

    buttons[1]?.click();
    await nextTick();
    expect(update).toHaveBeenCalledWith('fade-slide');
    expect(buttons[1]?.getAttribute('aria-pressed')).toBe('true');
  });
});
