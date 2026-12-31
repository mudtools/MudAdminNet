/* eslint-disable vue/one-component-per-file -- 测试仅替换通知弹层的外围依赖。 */
import type { PropType } from 'vue';

import type { NotificationItem } from './types';

import { createApp, h, nextTick, ref } from 'vue';

import { afterEach, describe, expect, it, vi } from 'vitest';

import Notification from './notification.vue';

vi.mock('@mud/foundation', () => ({
  cn: (...values: unknown[]) =>
    values
      .filter((value): value is string => typeof value === 'string')
      .join(' '),
}));

vi.mock('@mud/ui/adapter', async () => {
  const { defineComponent } = await import('vue');
  return {
    VbenScrollbar: defineComponent({
      setup(_props, { slots }) {
        return () => slots.default?.();
      },
    }),
  };
});

vi.mock('@mud/ui/icons', async () => {
  const { defineComponent, h } = await import('vue');
  const createIcon = (name: string) =>
    defineComponent({
      setup() {
        return () => h('span', { 'aria-hidden': 'true', 'data-icon': name });
      },
    });
  return { Bell: createIcon('Bell'), MailCheck: createIcon('MailCheck') };
});

vi.mock('@mud/ui/locales', () => ({
  useI18n: () => ({ t: (key: string) => key }),
}));

vi.mock('antdv-next', async () => {
  const { defineComponent, h } = await import('vue');
  const Button = defineComponent({
    props: { disabled: Boolean },
    setup(props, { slots }) {
      return () =>
        h(
          'button',
          { disabled: props.disabled, type: 'button' },
          slots.default?.(),
        );
    },
  });
  const Popover = defineComponent({
    props: { open: Boolean },
    setup(props, { slots }) {
      return () =>
        h('div', { 'data-popover-open': String(props.open) }, [
          slots.default?.(),
          props.open ? slots.content?.() : undefined,
        ]);
    },
  });
  const Segmented = defineComponent({
    props: {
      options: {
        default: () => [],
        type: Array as PropType<Array<{ label: string; value: string }>>,
      },
      value: { default: '', type: String },
    },
    emits: ['update:value'],
    setup(props, { emit }) {
      return () =>
        h(
          'div',
          { role: 'tablist' },
          props.options.map((option) =>
            h(
              'button',
              {
                'aria-selected': String(props.value === option.value),
                onClick: () => emit('update:value', option.value),
                role: 'tab',
                type: 'button',
              },
              option.label,
            ),
          ),
        );
    },
  });
  return { Button, Popover, Segmented };
});

const notice: NotificationItem = {
  avatar: '/notice.png',
  date: '2026-11-27 09:00',
  id: 'notice-1',
  isRead: false,
  message: '通知内容',
  title: '通知标题',
  type: 'notice',
};

const todo: NotificationItem = {
  avatar: '/todo.png',
  date: '2026-11-27 10:00',
  id: 'todo-1',
  isRead: true,
  message: '待办内容',
  title: '待办标题',
  type: 'todo',
};

const apps: ReturnType<typeof createApp>[] = [];

function mountNotification(
  props: Record<string, unknown> = {},
  initialTab = 'notice',
) {
  const click = vi.fn();
  const currentTab = ref(initialTab);
  const makeAll = vi.fn();
  const updateTab = vi.fn();
  const root = document.createElement('div');
  document.body.append(root);
  const app = createApp({
    setup() {
      return () =>
        h(Notification, {
          ...props,
          currentTab: currentTab.value,
          onClick: click,
          onMakeAll: makeAll,
          'onUpdate:currentTab': (value: string) => {
            currentTab.value = value;
            updateTab(value);
          },
        });
    },
  });
  app.mount(root);
  apps.push(app);
  return { click, makeAll, root, updateTab };
}

async function openNotification(root: HTMLElement) {
  const trigger = root.querySelector<HTMLButtonElement>('button');
  if (!trigger) throw new Error('未渲染通知触发器');
  trigger.click();
  await nextTick();
  expect(root.querySelector('[data-popover-open="true"]')).not.toBeNull();
}

afterEach(() => {
  for (const app of apps.splice(0)) app.unmount();
  document.body.replaceChildren();
});

describe('Notification', () => {
  it('点击通知时抛出对应的完整通知对象', async () => {
    const { click, root } = mountNotification({
      notifications: [notice, todo],
    });
    await openNotification(root);

    const item = [...root.querySelectorAll('li')].find((element) =>
      element.textContent?.includes(notice.title),
    );
    if (!item) throw new Error('未渲染通知列表项');
    item.click();
    await nextTick();

    expect(click).toHaveBeenCalledTimes(1);
    expect(click).toHaveBeenCalledWith(notice);
  });

  it('点击全部已读入口时抛出 makeAll 事件', async () => {
    const { makeAll, root } = mountNotification({ notifications: [notice] });
    await openNotification(root);

    const button = root
      .querySelector('[data-icon="MailCheck"]')
      ?.closest<HTMLButtonElement>('button');
    if (!button) throw new Error('未渲染全部已读按钮');
    expect(button.disabled).toBe(false);
    button.click();
    await nextTick();

    expect(makeAll).toHaveBeenCalledTimes(1);
  });

  it('切换 tab 后只渲染当前类型且同步 currentTab', async () => {
    const { root, updateTab } = mountNotification({
      notifications: [notice, todo],
      tabList: [
        { label: '通知', value: 'notice' },
        { label: '待办', value: 'todo' },
      ],
    });
    await openNotification(root);

    expect(root.textContent).toContain(notice.title);
    expect(root.textContent).not.toContain(todo.title);
    const tab = [
      ...root.querySelectorAll<HTMLButtonElement>('[role="tab"]'),
    ].find((element) => element.textContent === '待办');
    if (!tab) throw new Error('未渲染待办 tab');
    tab.click();
    await nextTick();

    expect(updateTab).toHaveBeenCalledWith('todo');
    expect(tab.getAttribute('aria-selected')).toBe('true');
    expect(root.textContent).toContain(todo.title);
    expect(root.textContent).not.toContain(notice.title);
  });

  it('有 tabList 但未指定 currentTab 时默认展示首个分类', async () => {
    const { root } = mountNotification(
      {
        notifications: [notice, todo],
        tabList: [
          { label: '通知', value: 'notice' },
          { label: '待办', value: 'todo' },
        ],
      },
      '',
    );
    await openNotification(root);

    expect(root.textContent).toContain(notice.title);
    expect(root.textContent).not.toContain(todo.title);
  });

  it('没有通知时渲染空态并禁用全部已读', async () => {
    const { makeAll, root } = mountNotification({ notifications: [] });
    await openNotification(root);

    expect(root.textContent).toContain('common.noData');
    expect(root.querySelector('li')).toBeNull();
    const button = root
      .querySelector('[data-icon="MailCheck"]')
      ?.closest<HTMLButtonElement>('button');
    if (!button) throw new Error('未渲染全部已读按钮');
    expect(button.disabled).toBe(true);
    button.click();
    await nextTick();
    expect(makeAll).not.toHaveBeenCalled();
  });
});
