/* eslint-disable vue/one-component-per-file, vue/require-prop-types -- 轻量组件替身集中定义，避免为测试拆出多个文件。 */

import type { SysMessageVo } from '@/api/system/message';
import type { DescriptionsItemType } from 'antdv-next';

import type { VNode } from 'vue';

import { createApp, nextTick } from 'vue';

import { localeRuntime } from '@/locales';
import { createPinia } from 'pinia';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import MessagesView from './index.vue';

const mocks = vi.hoisted(() => ({
  batchMarkMessageRead: vi.fn(),
  getDictData: vi.fn(),
  getDictDataBatch: vi.fn(),
  getMessageBox: vi.fn(),
  markMessageRead: vi.fn(),
  messageError: vi.fn(),
  push: vi.fn(),
  resolveMessageLink: vi.fn(),
}));

vi.mock('@/api/system/message', () => ({
  batchMarkMessageRead: mocks.batchMarkMessageRead,
  getMessageBox: mocks.getMessageBox,
  markMessageRead: mocks.markMessageRead,
}));

vi.mock('@/api/core/dict', () => ({
  getDictData: mocks.getDictData,
  getDictDataBatch: mocks.getDictDataBatch,
}));

vi.mock('vue-router', () => ({
  useRouter: () => ({ push: mocks.push }),
}));

vi.mock('./deep-link', () => ({
  resolveMessageLink: mocks.resolveMessageLink,
}));

vi.mock('@mud/ui/business', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@mud/ui/business')>();
  const { defineComponent, h } = await import('vue');
  const DescriptionsCard = defineComponent({
    props: ['items', 'title'],
    setup(props) {
      return () =>
        h(
          'section',
          { 'data-descriptions-card': props.title },
          props.items.map((item: DescriptionsItemType) =>
            h('div', { 'data-description-key': item.key }, [
              h('span', [item.label as string]),
              h('span', [item.content as string | VNode]),
            ]),
          ),
        );
    },
  });
  return { ...actual, DescriptionsCard };
});

vi.mock('antdv-next', async (importOriginal) => {
  const actual = await importOriginal<typeof import('antdv-next')>();
  const { defineComponent, h } = await import('vue');
  const Slot = defineComponent({
    setup(_, { slots }) {
      return () => h('div', slots.default?.());
    },
  });
  const Button = defineComponent({
    emits: ['click'],
    setup(_, { emit, slots }) {
      return () =>
        h('button', { onClick: () => emit('click') }, slots.default?.());
    },
  });
  const Tabs = defineComponent({
    props: ['activeKey', 'items'],
    emits: ['change'],
    setup(props, { emit }) {
      return () =>
        h(
          'div',
          (props.items as { key: string; label: string }[]).map((item) =>
            h(
              'button',
              {
                'data-tab-key': item.key,
                onClick: () => emit('change', item.key),
              },
              item.label,
            ),
          ),
        );
    },
  });
  const Checkbox = defineComponent({
    props: ['checked', 'disabled'],
    emits: ['change', 'update:checked'],
    setup(props, { emit }) {
      return () =>
        h('input', {
          checked: Boolean(props.checked),
          disabled: Boolean(props.disabled),
          onChange: (event: Event) => {
            const target = event.target as HTMLInputElement;
            emit('update:checked', target.checked);
            emit('change', { target });
          },
          type: 'checkbox',
        });
    },
  });
  const Drawer = defineComponent({
    setup(_, { slots }) {
      return () => h('div', [slots.default?.(), slots.footer?.()]);
    },
  });
  const Badge = defineComponent({
    props: ['count'],
    setup(props, { slots }) {
      return () =>
        h('span', { 'data-unread-count': props.count }, slots.default?.());
    },
  });
  const Empty = Object.assign(
    defineComponent({
      setup() {
        return () => h('div', '暂无消息');
      },
    }),
    { PRESENTED_IMAGE_SIMPLE: 'empty' },
  );

  return {
    ...actual,
    Alert: Slot,
    Badge,
    Button,
    Checkbox,
    Drawer,
    Empty,
    Pagination: Slot,
    Spin: Slot,
    Tabs,
    Tag: Slot,
    message: { error: mocks.messageError },
  };
});

function message(messageId: string, isRead: boolean): SysMessageVo {
  return {
    category: 'notice',
    content: `内容 ${messageId}`,
    createTime: '2026-11-22 10:00:00',
    data: {},
    isRead,
    message: `摘要 ${messageId}`,
    messageId,
    path: null,
    readAt: isRead ? '2026-11-22 10:01:00' : null,
    source: 'backend',
    title: `标题 ${messageId}`,
    type: 'message',
  };
}

const mounted: ReturnType<typeof createApp>[] = [];

function mountView() {
  const root = document.createElement('div');
  document.body.append(root);
  const app = createApp(MessagesView);
  app.use(createPinia());
  app.use(localeRuntime.i18n);
  app.mount(root);
  mounted.push(app);
  return root;
}

function button(root: HTMLElement, text: string) {
  const element = [...root.querySelectorAll('button')].find((candidate) =>
    candidate.textContent?.trim().startsWith(text),
  );
  if (!element) throw new Error(`未找到按钮：${text}`);
  return element;
}

async function flush() {
  await new Promise((resolve) => setTimeout(resolve, 0));
  await nextTick();
}

beforeEach(() => {
  vi.resetAllMocks();
  mocks.getDictData.mockResolvedValue([
    { dictLabel: '通知', dictValue: 'notice', listClass: 'primary' },
    { dictLabel: '系统', dictValue: 'system', listClass: 'default' },
    { dictLabel: '工作流', dictValue: 'workflow', listClass: 'info' },
  ]);
  mocks.getDictDataBatch.mockImplementation(async (types: string[]) => {
    const rows = await mocks.getDictData();
    return Object.fromEntries(types.map((type) => [type, rows]));
  });
});

afterEach(() => {
  for (const app of mounted.splice(0)) app.unmount();
  document.body.replaceChildren();
});

describe('业务端消息中心已读状态', () => {
  it('单条返回 false 表示此前已读，未读数以重新拉取的服务端值为准', async () => {
    mocks.getMessageBox
      .mockResolvedValueOnce({
        hasMore: false,
        list: [message('1', false)],
        unreadCount: 9,
      })
      .mockResolvedValueOnce({
        hasMore: false,
        list: [message('1', true)],
        unreadCount: 2,
      });
    mocks.markMessageRead.mockResolvedValue(false);
    const root = mountView();
    await vi.waitFor(() =>
      expect(root.querySelectorAll('article')).toHaveLength(1),
    );

    button(root, '标记已读').click();
    await vi.waitFor(() =>
      expect(mocks.getMessageBox).toHaveBeenCalledTimes(2),
    );

    expect(mocks.markMessageRead).toHaveBeenCalledWith('1');
    expect(mocks.getMessageBox).toHaveBeenLastCalledWith({
      category: 'notice',
      pageNum: 1,
      pageSize: 20,
    });
    expect(
      root
        .querySelector('[data-unread-count]')
        ?.getAttribute('data-unread-count'),
    ).toBe('2');
    expect(root.querySelector('article')?.textContent).toContain('已读');
  });

  it('批量实际影响一条时按刷新结果更新，不按请求两条扣减', async () => {
    mocks.getMessageBox
      .mockResolvedValueOnce({
        hasMore: false,
        list: [message('1', false), message('2', false)],
        unreadCount: 5,
      })
      .mockResolvedValueOnce({
        hasMore: false,
        list: [message('1', true), message('2', false)],
        unreadCount: 1,
      });
    mocks.batchMarkMessageRead.mockResolvedValue(1);
    const root = mountView();
    await vi.waitFor(() =>
      expect(root.querySelectorAll('article')).toHaveLength(2),
    );

    for (const checkbox of root.querySelectorAll<HTMLInputElement>(
      'article input',
    )) {
      checkbox.click();
    }
    await nextTick();
    button(root, '批量已读').click();
    await vi.waitFor(() =>
      expect(mocks.getMessageBox).toHaveBeenCalledTimes(2),
    );
    await flush();

    expect(mocks.batchMarkMessageRead).toHaveBeenCalledWith(['1', '2']);
    const articles = root.querySelectorAll('article');
    expect(articles[0]?.textContent).toContain('已读');
    expect(articles[1]?.textContent).toContain('未读');
    expect(
      root
        .querySelector('[data-unread-count]')
        ?.getAttribute('data-unread-count'),
    ).toBe('1');
  });

  it('消息详情展示分类、来源、时间与已读状态', async () => {
    mocks.getMessageBox.mockResolvedValue({
      hasMore: false,
      list: [message('1', true)],
      unreadCount: 0,
    });
    const root = mountView();
    await vi.waitFor(() =>
      expect(root.querySelectorAll('article')).toHaveLength(1),
    );

    button(root, '查看详情').click();
    // 分类文案来自字典接口，等 store 就绪后再断言
    await vi.waitFor(() => {
      const detail = root.querySelector('[data-descriptions-card="消息信息"]');
      expect(detail?.textContent).toContain('通知');
    });

    const details = root.querySelector('[data-descriptions-card="消息信息"]');
    expect(details?.textContent).toContain('分类');
    expect(details?.textContent).toContain('通知');
    expect(details?.textContent).toContain('backend');
    expect(details?.textContent).toContain('2026-11-22 10:00');
    expect(details?.textContent).toContain('2026-11-22 10:01');
    expect(details?.textContent).toContain('已读');
  });

  it('切换分类后按新分类从第一页重新拉取', async () => {
    mocks.getMessageBox.mockImplementation(
      async ({ category }: { category: string }) => ({
        hasMore: false,
        list: [message(`in-${category}`, false)],
        unreadCount: 1,
      }),
    );
    const root = mountView();
    await vi.waitFor(() =>
      expect(root.querySelectorAll('article')).toHaveLength(1),
    );

    const systemTab = [...root.querySelectorAll('button')].find(
      (candidate) => candidate.getAttribute('data-tab-key') === 'system',
    );
    if (!systemTab) throw new Error('未找到系统分类标签');
    systemTab.click();

    await vi.waitFor(() =>
      expect(mocks.getMessageBox).toHaveBeenLastCalledWith({
        category: 'system',
        pageNum: 1,
        pageSize: 20,
      }),
    );
  });

  it('详情打开可解析的业务链接并跳转', async () => {
    const linked = {
      ...message('1', true),
      path: '/workflow/leave/start',
    };
    mocks.getMessageBox.mockResolvedValue({
      hasMore: false,
      list: [linked],
      unreadCount: 0,
    });
    mocks.resolveMessageLink.mockReturnValue({
      fullPath: '/workflow/leave/start',
    });
    const root = mountView();
    await vi.waitFor(() =>
      expect(root.querySelectorAll('article')).toHaveLength(1),
    );

    button(root, '查看详情').click();
    await flush();
    button(root, '打开相关页面').click();
    await flush();

    expect(mocks.resolveMessageLink).toHaveBeenCalled();
    expect(mocks.push).toHaveBeenCalledWith('/workflow/leave/start');
  });
});
