/* eslint-disable vue/one-component-per-file -- 测试替身集中定义，避免拆出无业务意义的组件文件。 */

import type { MobileMessage, MobileMessagePage } from '@/types/mobile';

import { createApp, nextTick } from 'vue';

import MessagesView from '@/views/messages/MessagesView.vue';
import messagesSource from '@/views/messages/MessagesView.vue?raw';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

const mocks = vi.hoisted(() => {
  type Handler = (payload: unknown) => void;
  const listeners = new Map<string, Set<Handler>>();
  const emitted: string[] = [];
  return {
    bus: {
      emit(name: string, payload?: unknown) {
        emitted.push(name);
        for (const handler of [...(listeners.get(name) ?? [])]) {
          handler(payload);
        }
      },
      emitted,
      on(name: string, handler: Handler) {
        const set = listeners.get(name) ?? new Set<Handler>();
        listeners.set(name, set);
        set.add(handler);
        return () => {
          set.delete(handler);
        };
      },
      reset() {
        listeners.clear();
        emitted.length = 0;
      },
      size(name: string) {
        return listeners.get(name)?.size ?? 0;
      },
    },
    deepLink: vi.fn(),
    markMessageRead: vi.fn(),
    markMessagesRead: vi.fn(),
    messages: vi.fn(),
    network: { online: true },
    push: vi.fn(),
    showToast: vi.fn(),
  };
});

const dicts = vi.hoisted(() => ({
  messageCategory: [
    { label: '通知', value: 'notice' },
    { label: '系统', value: 'system' },
    { label: '工作流', value: 'workflow' },
  ],
}));

vi.mock('@/utils/dict', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@/utils/dict')>();
  const { computed } = await import('vue');
  return {
    ...actual,
    useDictOptions: () => computed(() => dicts.messageCategory),
  };
});

vi.mock('@/adapters/mobile-ui', async () => {
  const { defineComponent, h } = await import('vue');
  const Slot = defineComponent({
    setup(_, { slots }) {
      return () => h('div', { class: 'stub' }, slots.default?.());
    },
  });
  const Button = defineComponent({
    emits: ['click'],
    setup(_, { emit, slots }) {
      return () =>
        h(
          'button',
          { class: 'stub-button', onClick: () => emit('click') },
          slots.default?.(),
        );
    },
  });
  // Vant List 的触底检测依赖布局，这里换成可控按钮：点一下即 emit('load')
  const List = defineComponent({
    props: {
      error: Boolean,
      errorText: String,
      finished: Boolean,
      loading: Boolean,
    },
    emits: ['load', 'update:error', 'update:loading'],
    setup(props, { emit, slots }) {
      return () =>
        h('div', { class: 'list-stub' }, [
          slots.default?.(),
          props.loading ? slots.loading?.() : null,
          props.finished ? slots.finished?.() : null,
          props.error
            ? h(
                'button',
                {
                  class: 'list-stub__error',
                  onClick: () => {
                    emit('update:error', false);
                    emit('load');
                  },
                },
                props.errorText,
              )
            : null,
          h(
            'button',
            { class: 'list-stub__more', onClick: () => emit('load') },
            '加载更多',
          ),
        ]);
    },
  });
  return {
    Button,
    Cell: Slot,
    CellGroup: Slot,
    Checkbox: Slot,
    Dialog: Slot,
    Empty: Slot,
    Field: Slot,
    Form: Slot,
    Icon: Slot,
    List,
    Loading: Slot,
    NavBar: Slot,
    Popup: Slot,
    PullRefresh: Slot,
    Sticky: Slot,
    Tab: Slot,
    Tabbar: Slot,
    TabbarItem: Slot,
    Tabs: Slot,
    Tag: Slot,
    showToast: mocks.showToast,
  };
});

vi.mock('@/composables/use-app-name', async () => {
  const { computed } = await import('vue');
  return { useAppName: () => computed(() => 'Mud 移动端') };
});

vi.mock('@/utils/inject', () => ({
  useAppEventBus: () => mocks.bus,
  useMobileApi: () => ({
    markMessageRead: mocks.markMessageRead,
    markMessagesRead: mocks.markMessagesRead,
    messages: mocks.messages,
  }),
  useNetwork: () => mocks.network,
}));

vi.mock('@/utils/route', () => ({
  resolveAppDeepLink: mocks.deepLink,
}));

vi.mock('vue-router', () => ({
  useRoute: () => ({ meta: {}, name: 'messages' }),
  useRouter: () => ({ back: vi.fn(), push: mocks.push, replace: vi.fn() }),
}));

const mounted: ReturnType<typeof createApp>[] = [];

function mountView() {
  const root = document.createElement('div');
  document.body.append(root);
  const app = createApp(MessagesView);
  app.mount(root);
  mounted.push(app);
  return root;
}

async function flush() {
  await new Promise((resolve) => setTimeout(resolve, 0));
  await nextTick();
}

function message(overrides: Partial<MobileMessage> = {}): MobileMessage {
  return {
    category: 'notice',
    content: '消息内容',
    createTime: '2026-12-05T09:00:00',
    isRead: true,
    message: '消息摘要',
    messageId: '9007199254740993',
    path: null,
    title: '消息标题',
    type: 'message',
    ...overrides,
  };
}

function page(
  items: MobileMessage[],
  unreadCount = 0,
  hasMore = false,
): MobileMessagePage {
  return { hasMore, items, unreadCount };
}

function unreadText(root: HTMLElement) {
  return (
    root
      .querySelector('.messages__unread')
      ?.textContent?.replace(/\s+/g, ' ')
      .trim() ?? ''
  );
}

beforeEach(() => {
  vi.resetAllMocks();
  mocks.bus.reset();
  mocks.network.online = true;
  mocks.deepLink.mockReturnValue(undefined);
  mocks.markMessageRead.mockResolvedValue(true);
  mocks.markMessagesRead.mockResolvedValue(1);
  mocks.messages.mockResolvedValue(page([]));
});

afterEach(() => {
  vi.useRealTimers();
  for (const app of mounted.splice(0)) app.unmount();
  document.body.replaceChildren();
});

describe('移动端消息中心（改版）', () => {
  it('首屏只发一次列表请求，不与 Vant 自动触底检测重复', async () => {
    mocks.messages.mockResolvedValue(page([message({ isRead: false })], 1));

    const root = mountView();
    await vi.waitFor(() =>
      expect(root.querySelectorAll('.message')).toHaveLength(1),
    );

    expect(mocks.messages).toHaveBeenCalledTimes(1);
    expect(mocks.messages).toHaveBeenCalledWith({
      category: 'notice',
      pageNum: 1,
      pageSize: 20,
    });
    expect(messagesSource).toContain(':immediate-check="false"');
  });

  it('B-11：单条已读只做本地乐观更新，不为刷新未读数重拉整页列表', async () => {
    mocks.messages.mockResolvedValue(page([message({ isRead: false })], 9));

    const root = mountView();
    await vi.waitFor(() =>
      expect(root.querySelectorAll('.message')).toHaveLength(1),
    );
    expect(unreadText(root)).toContain('9');

    root.querySelector<HTMLButtonElement>('.message')?.click();
    await vi.waitFor(() =>
      expect(mocks.markMessageRead).toHaveBeenCalledWith('9007199254740993'),
    );
    await flush();

    // 关键：已读后没有第二次整页请求
    expect(mocks.messages).toHaveBeenCalledTimes(1);
    expect(unreadText(root)).toContain('8');
    expect(
      root.querySelector('.message')?.classList.contains('is-unread'),
    ).toBe(false);
    expect(root.querySelector('.message__dot')).toBeNull();
    // 仍然要通知角标与首页重算
    expect(mocks.bus.emitted).toContain('messages:changed');
  });

  it('B-11：单条已读失败时回滚本地状态并提示，同样不重拉列表', async () => {
    mocks.messages.mockResolvedValue(page([message({ isRead: false })], 9));
    mocks.markMessageRead.mockRejectedValue(new Error('boom'));

    const root = mountView();
    await vi.waitFor(() =>
      expect(root.querySelectorAll('.message')).toHaveLength(1),
    );

    root.querySelector<HTMLButtonElement>('.message')?.click();
    await vi.waitFor(() =>
      expect(mocks.showToast).toHaveBeenCalledWith('标记已读失败，请稍后重试'),
    );
    await flush();

    expect(mocks.messages).toHaveBeenCalledTimes(1);
    expect(unreadText(root)).toContain('9');
    expect(
      root.querySelector('.message')?.classList.contains('is-unread'),
    ).toBe(true);
    expect(mocks.bus.emitted).not.toContain('messages:changed');
  });

  it('一键全部已读只覆盖已加载未读，并按服务端 100 条上限分批', async () => {
    const items = Array.from({ length: 150 }, (_, index) =>
      message({ isRead: false, messageId: String(index + 1) }),
    );
    mocks.messages.mockResolvedValue(page(items, 150));

    const root = mountView();
    await vi.waitFor(() =>
      expect(root.querySelectorAll('.message')).toHaveLength(150),
    );

    root.querySelector<HTMLButtonElement>('.messages__read-all')?.click();
    await vi.waitFor(() =>
      expect(mocks.markMessagesRead).toHaveBeenCalledTimes(2),
    );
    await flush();

    expect(mocks.markMessagesRead.mock.calls[0]?.[0]).toHaveLength(100);
    expect(mocks.markMessagesRead.mock.calls[1]?.[0]).toHaveLength(50);
    // 自己发的 messages:changed 不能触发自身整页重拉
    expect(mocks.messages).toHaveBeenCalledTimes(1);
    expect(mocks.bus.emitted).toContain('messages:changed');
    expect(mocks.showToast).toHaveBeenCalledWith('已标记 150 条为已读');
    expect(root.querySelectorAll('.message.is-unread')).toHaveLength(0);
  });

  it('批量已读失败时整体回滚，不留半已读状态', async () => {
    mocks.messages.mockResolvedValue(
      page(
        [
          message({ isRead: false, messageId: '1' }),
          message({ isRead: false, messageId: '2' }),
        ],
        2,
      ),
    );
    mocks.markMessagesRead.mockRejectedValue(new Error('boom'));

    const root = mountView();
    await vi.waitFor(() =>
      expect(root.querySelectorAll('.message')).toHaveLength(2),
    );

    root.querySelector<HTMLButtonElement>('.messages__read-all')?.click();
    await vi.waitFor(() =>
      expect(mocks.showToast).toHaveBeenCalledWith(
        '批量标记已读失败，请稍后重试',
      ),
    );
    await flush();

    expect(root.querySelectorAll('.message.is-unread')).toHaveLength(2);
    expect(unreadText(root)).toContain('2');
    expect(mocks.messages).toHaveBeenCalledTimes(1);
  });

  it('外部推送事件合并成一次列表重拉', async () => {
    mocks.messages.mockResolvedValue(page([message()], 0));

    const root = mountView();
    await vi.waitFor(() => expect(mocks.messages).toHaveBeenCalledTimes(1));

    mocks.bus.emit('message:received', {});
    mocks.bus.emit('messages:changed', undefined);
    await vi.waitFor(() => expect(mocks.messages).toHaveBeenCalledTimes(2));
    await flush();

    expect(mocks.messages).toHaveBeenCalledTimes(2);
    expect(root.querySelectorAll('.message')).toHaveLength(1);
  });

  it('触底加载按页追加，没有更多时给出收尾文案', async () => {
    mocks.messages
      .mockResolvedValueOnce(page([message({ messageId: '1' })], 0, true))
      .mockResolvedValueOnce(page([message({ messageId: '2' })], 0, false));

    const root = mountView();
    await vi.waitFor(() =>
      expect(root.querySelectorAll('.message')).toHaveLength(1),
    );

    root.querySelector<HTMLButtonElement>('.list-stub__more')?.click();
    await vi.waitFor(() =>
      expect(root.querySelectorAll('.message')).toHaveLength(2),
    );
    await flush();

    expect(mocks.messages).toHaveBeenLastCalledWith({
      category: 'notice',
      pageNum: 2,
      pageSize: 20,
    });
    expect(root.textContent).toContain('没有更多了');
  });

  it('点击消息用 resolveAppDeepLink 解析深链后跳转', async () => {
    mocks.messages.mockResolvedValue(
      page([message({ path: '/workflow/task/taskWaiting' })], 0),
    );
    mocks.deepLink.mockReturnValue('/tasks/wait');

    const root = mountView();
    await vi.waitFor(() =>
      expect(root.querySelectorAll('.message')).toHaveLength(1),
    );

    root.querySelector<HTMLButtonElement>('.message')?.click();
    await flush();

    expect(mocks.deepLink).toHaveBeenCalledWith('/workflow/task/taskWaiting');
    expect(mocks.push).toHaveBeenCalledWith('/tasks/wait');
  });

  it('深链未映射时给出可解释提示且不跳转', async () => {
    mocks.messages.mockResolvedValue(
      page([message({ path: '/workflow/task/myDocument' })], 0),
    );
    mocks.deepLink.mockReturnValue(undefined);

    const root = mountView();
    await vi.waitFor(() =>
      expect(root.querySelectorAll('.message')).toHaveLength(1),
    );

    root.querySelector<HTMLButtonElement>('.message')?.click();
    await flush();

    expect(mocks.showToast).toHaveBeenCalledWith('该消息在当前端不可打开');
    expect(mocks.push).not.toHaveBeenCalled();
  });

  it('时间展示为相对时间（刚刚 / N 分钟前 / 昨天）', async () => {
    vi.useFakeTimers({ toFake: ['Date'] });
    vi.setSystemTime(new Date('2026-12-05T10:00:00'));
    mocks.messages.mockResolvedValue(
      page(
        [
          message({ createTime: '2026-12-05T09:59:40', messageId: '1' }),
          message({ createTime: '2026-12-05T09:55:00', messageId: '2' }),
          message({ createTime: '2026-12-04T18:00:00', messageId: '3' }),
        ],
        0,
      ),
    );

    const root = mountView();
    await vi.waitFor(() =>
      expect(root.querySelectorAll('.message__time')).toHaveLength(3),
    );

    const times = [...root.querySelectorAll('.message__time')].map((node) =>
      node.textContent?.trim(),
    );
    expect(times).toEqual(['刚刚', '5 分钟前', '昨天']);
  });

  it('搜索只过滤已加载消息，不额外发请求', async () => {
    mocks.messages.mockResolvedValue(
      page(
        [
          message({ messageId: '1', title: '请假审批' }),
          message({ messageId: '2', title: '报销审批' }),
        ],
        0,
      ),
    );

    const root = mountView();
    await vi.waitFor(() =>
      expect(root.querySelectorAll('.message')).toHaveLength(2),
    );

    const input = root.querySelector<HTMLInputElement>(
      '.mud-search-bar__input',
    );
    expect(input).not.toBeNull();
    if (input) {
      input.value = '报销';
      input.dispatchEvent(new Event('input'));
    }
    await flush();

    expect(root.querySelectorAll('.message')).toHaveLength(1);
    expect(root.querySelector('.message__title')?.textContent).toContain(
      '报销',
    );
    expect(mocks.messages).toHaveBeenCalledTimes(1);
  });

  it('搜索无命中时给出明确提示而不是空列表', async () => {
    mocks.messages.mockResolvedValue(page([message({ title: '请假审批' })], 0));

    const root = mountView();
    await vi.waitFor(() =>
      expect(root.querySelectorAll('.message')).toHaveLength(1),
    );

    const input = root.querySelector<HTMLInputElement>(
      '.mud-search-bar__input',
    );
    if (input) {
      input.value = '不存在的关键字';
      input.dispatchEvent(new Event('input'));
    }
    await flush();

    expect(root.querySelectorAll('.message')).toHaveLength(0);
    expect(root.querySelector('.messages__no-match')?.textContent).toContain(
      '不存在的关键字',
    );
  });

  it('离线时不发请求并落到可解释的错误态，恢复网络后自动重拉', async () => {
    mocks.network.online = false;
    mocks.messages.mockResolvedValue(page([message()], 0));

    const root = mountView();
    await flush();

    expect(mocks.messages).not.toHaveBeenCalled();
    expect(root.querySelector('.mud-error-state')).not.toBeNull();
    expect(root.textContent).toContain('网络连接已断开');

    mocks.network.online = true;
    mocks.bus.emit('network:change', true);
    await vi.waitFor(() => expect(mocks.messages).toHaveBeenCalledTimes(1));
    await flush();

    expect(root.querySelectorAll('.message')).toHaveLength(1);
  });

  it('卸载后摘除全部事件监听，不再触发任何请求', async () => {
    mocks.messages.mockResolvedValue(page([message()], 0));

    mountView();
    await vi.waitFor(() => expect(mocks.messages).toHaveBeenCalledTimes(1));
    await flush();

    for (const app of mounted.splice(0)) app.unmount();
    expect(mocks.bus.size('messages:changed')).toBe(0);
    expect(mocks.bus.size('message:received')).toBe(0);
    expect(mocks.bus.size('app:resume')).toBe(0);
    expect(mocks.bus.size('network:change')).toBe(0);

    mocks.bus.emit('message:received', {});
    mocks.bus.emit('messages:changed', undefined);
    mocks.bus.emit('app:resume', undefined);
    await new Promise((resolve) => setTimeout(resolve, 300));

    expect(mocks.messages).toHaveBeenCalledTimes(1);
  });
});
