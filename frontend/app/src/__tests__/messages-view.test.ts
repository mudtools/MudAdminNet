import type { MobileMessage } from '@/types/mobile';

import { createApp } from 'vue';

import MessagesView from '@/views/messages/MessagesView.vue';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

const mocks = vi.hoisted(() => ({
  markMessageRead: vi.fn(),
  messages: vi.fn(),
  off: vi.fn(),
  push: vi.fn(),
  showToast: vi.fn(),
}));

vi.mock('@/adapters/mobile-ui', async () => {
  const { defineComponent, h } = await import('vue');
  const Slot = defineComponent({
    setup(_, { slots }) {
      return () => h('div', slots.default?.());
    },
  });
  return {
    Empty: Slot,
    Icon: Slot,
    List: Slot,
    PullRefresh: Slot,
    Sticky: Slot,
    Tab: Slot,
    Tabs: Slot,
    Tag: Slot,
    showToast: mocks.showToast,
  };
});

vi.mock('@/components/ErrorState.vue', async () => {
  const { defineComponent } = await import('vue');
  return { default: defineComponent({ render: () => null }) };
});
vi.mock('@/components/PageHeader.vue', async () => {
  const { defineComponent } = await import('vue');
  return { default: defineComponent({ render: () => null }) };
});
vi.mock('@/native/deep-link', () => ({
  mobileDeepLink: () => null,
}));

vi.mock('@/utils/inject', () => ({
  useAppEventBus: () => ({
    on: vi.fn(() => mocks.off),
  }),
  useMobileApi: () => ({
    markMessageRead: mocks.markMessageRead,
    messages: mocks.messages,
  }),
  useNetwork: () => ({ online: true }),
}));

vi.mock('vue-router', () => ({
  useRouter: () => ({ push: mocks.push }),
}));

function message(isRead: boolean): MobileMessage {
  return {
    category: 'notice',
    content: '消息内容',
    createTime: '2026-11-22T10:00:00Z',
    isRead,
    message: '消息摘要',
    messageId: '9007199254740993',
    path: null,
    title: '消息标题',
    type: 'message',
  };
}

const mounted: ReturnType<typeof createApp>[] = [];

function mountView() {
  const root = document.createElement('div');
  document.body.append(root);
  const app = createApp(MessagesView);
  app.mount(root);
  mounted.push(app);
  return root;
}

beforeEach(() => {
  vi.resetAllMocks();
});

afterEach(() => {
  for (const app of mounted.splice(0)) app.unmount();
  document.body.replaceChildren();
});

describe('移动端消息中心已读状态', () => {
  it('单条返回 false 后刷新服务端未读数，不无条件扣减', async () => {
    mocks.messages
      .mockResolvedValueOnce({
        hasMore: false,
        items: [message(false)],
        unreadCount: 9,
      })
      .mockResolvedValueOnce({
        hasMore: false,
        items: [message(true)],
        unreadCount: 2,
      });
    mocks.markMessageRead.mockResolvedValue(false);
    const root = mountView();
    await vi.waitFor(() =>
      expect(root.querySelector('.message-card')).not.toBeNull(),
    );

    root.querySelector<HTMLButtonElement>('.message-card')?.click();
    await vi.waitFor(() => expect(mocks.messages).toHaveBeenCalledTimes(2));

    expect(mocks.markMessageRead).toHaveBeenCalledWith('9007199254740993');
    expect(mocks.messages).toHaveBeenLastCalledWith({
      category: 'notice',
      pageNum: 1,
      pageSize: 20,
    });
    expect(root.querySelector('.unread-total')?.textContent).toContain('2 条');
    expect(
      root.querySelector('.message-card')?.classList.contains('unread'),
    ).toBe(false);
  });

  it('标记失败保留未读状态与服务端未读数', async () => {
    mocks.messages.mockResolvedValueOnce({
      hasMore: false,
      items: [message(false)],
      unreadCount: 9,
    });
    mocks.markMessageRead.mockRejectedValue(new Error('network'));
    const root = mountView();
    await vi.waitFor(() =>
      expect(root.querySelector('.message-card')).not.toBeNull(),
    );

    root.querySelector<HTMLButtonElement>('.message-card')?.click();
    await vi.waitFor(() => expect(mocks.showToast).toHaveBeenCalled());

    expect(mocks.messages).toHaveBeenCalledTimes(1);
    expect(root.querySelector('.unread-total')?.textContent).toContain('9 条');
    expect(
      root.querySelector('.message-card')?.classList.contains('unread'),
    ).toBe(true);
    expect(mocks.showToast).toHaveBeenCalledWith('标记已读失败，请稍后重试');
  });
});
