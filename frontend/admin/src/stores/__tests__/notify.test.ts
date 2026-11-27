import type { NotificationMessage, NotificationResp } from '@/api';
import type { NotificationItem } from '@mud/contracts';

import { createPinia, setActivePinia } from 'pinia';
import { beforeEach, describe, expect, it, vi } from 'vitest';

import { useNotifyStore } from '../notify';

const mocks = vi.hoisted(() => ({
  batchMarkNotificationsRead: vi.fn(),
  close: vi.fn(),
  getNotificationList: vi.fn(),
  logout: vi.fn(),
  markNotificationRead: vi.fn(),
  registerStopHandler: vi.fn(),
  useNotifySse: vi.fn(),
}));

vi.mock('@/api', () => ({
  batchMarkNotificationsRead: mocks.batchMarkNotificationsRead,
  getNotificationList: mocks.getNotificationList,
  markNotificationRead: mocks.markNotificationRead,
}));

vi.mock('@/locales', () => ({
  $t: (key: string) => key,
}));

vi.mock('@/runtime', () => ({
  runtime: {
    sse: { registerStopHandler: mocks.registerStopHandler },
  },
}));

vi.mock('@/utils/sse', () => ({
  useNotifySse: mocks.useNotifySse,
}));

vi.mock('@/stores/auth', () => ({
  useAuthStore: () => ({ logout: mocks.logout }),
}));

vi.mock('@mud/ui/icons', () => ({
  SvgMessageUrl: 'message.svg',
}));

function message(
  messageId: string,
  isRead: boolean,
  category: NotificationMessage['category'] = 'notice',
): NotificationMessage {
  return {
    category,
    createTime: '2026-11-22 10:00:00',
    isRead,
    message: `消息 ${messageId}`,
    messageId,
    title: `标题 ${messageId}`,
  };
}

function page(
  category: NonNullable<NotificationMessage['category']>,
  list: NotificationMessage[] = [],
  unreadCount = 0,
): NotificationResp {
  return {
    hasMore: false,
    list: list.filter((item) => item.category === category),
    unreadCount,
  };
}

function item(messageId: string, isRead = false): NotificationItem {
  return {
    avatar: 'message.svg',
    date: '2026-11-22 10:00:00',
    id: messageId,
    isRead,
    message: messageId,
    title: messageId,
    type: 'notice',
  };
}

describe('管理端通知状态', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    setActivePinia(createPinia());
    mocks.useNotifySse.mockReturnValue({ close: mocks.close });
    mocks.getNotificationList.mockImplementation(async (query) =>
      page(query.category),
    );
    window.notification = {
      success: vi.fn(),
      warning: vi.fn(),
    } as unknown as typeof window.notification;
  });

  it('分类分页拉取正式 list 且未读数取服务端合计', async () => {
    mocks.getNotificationList.mockImplementation(async (query) =>
      query.category === 'notice'
        ? page('notice', [message('1', false)], 2)
        : query.category === 'system'
          ? page('system', [message('2', true, 'system')], 0)
          : page('workflow', [message('3', false, 'workflow')], 4),
    );
    const store = useNotifyStore();

    await store.refreshNotificationList();

    expect(
      mocks.getNotificationList.mock.calls.map(([query]) => query),
    ).toEqual([
      { category: 'notice', pageNum: 1, pageSize: 20 },
      { category: 'system', pageNum: 1, pageSize: 20 },
      { category: 'workflow', pageNum: 1, pageSize: 20 },
    ]);
    expect(store.notificationList).toHaveLength(3);
    expect(
      store.notificationList.every((entry) => typeof entry === 'object'),
    ).toBe(true);
    expect(
      store.notificationList.find((entry) => entry.id === '1')?.isRead,
    ).toBe(false);
    expect(
      store.notificationList.find((entry) => entry.id === '2')?.isRead,
    ).toBe(true);
    expect(store.unreadCount).toBe(6);
  });

  it.each([true, false])(
    '单条已读返回 %s 后按服务端结果刷新且不盲目扣减',
    async (firstRead) => {
      let serverMessage = message('1', false);
      mocks.getNotificationList.mockImplementation(async (query) =>
        query.category === 'notice'
          ? page('notice', [serverMessage], serverMessage.isRead ? 0 : 5)
          : page(query.category),
      );
      mocks.markNotificationRead.mockResolvedValue(firstRead);
      const store = useNotifyStore();
      await store.refreshNotificationList();
      const target = store.notificationList[0];
      if (!target) {
        throw new Error('通知列表不应为空');
      }
      serverMessage = message('1', true);

      await expect(store.setRead(target)).resolves.toBe(true);

      expect(mocks.markNotificationRead).toHaveBeenCalledWith('1');
      expect(store.notificationList[0]?.isRead).toBe(true);
      expect(store.unreadCount).toBe(0);
    },
  );

  it('批量实际影响少于请求数时按刷新结果更新已读状态', async () => {
    let serverMessages = [message('1', false), message('2', false)];
    mocks.getNotificationList.mockImplementation(async (query) =>
      query.category === 'notice'
        ? page(
            'notice',
            serverMessages,
            serverMessages.filter((entry) => !entry.isRead).length,
          )
        : page(query.category),
    );
    mocks.batchMarkNotificationsRead.mockResolvedValue(1);
    const store = useNotifyStore();
    await store.refreshNotificationList();
    serverMessages = [message('1', true), message('2', false)];

    await expect(store.setAllRead()).resolves.toBe(true);

    expect(mocks.batchMarkNotificationsRead).toHaveBeenCalledWith(['1', '2']);
    expect(
      store.notificationList.find((entry) => entry.id === '1')?.isRead,
    ).toBe(true);
    expect(
      store.notificationList.find((entry) => entry.id === '2')?.isRead,
    ).toBe(false);
    expect(store.unreadCount).toBe(1);
  });

  it('单条已读失败不修改本地状态或未读数', async () => {
    const warn = vi.spyOn(console, 'warn').mockImplementation(() => {});
    mocks.getNotificationList.mockImplementation(async (query) =>
      query.category === 'notice'
        ? page('notice', [message('1', false)], 3)
        : page(query.category),
    );
    mocks.markNotificationRead.mockRejectedValue(new Error('network'));
    const store = useNotifyStore();
    await store.refreshNotificationList();

    const target = store.notificationList[0];
    if (!target) {
      throw new Error('通知列表不应为空');
    }
    await expect(store.setRead(target)).resolves.toBe(false);

    expect(store.notificationList[0]?.isRead).toBe(false);
    expect(store.unreadCount).toBe(3);
    warn.mockRestore();
  });

  it('账号切换 reset 清空列表、未读数和监听且不再持久化本地已读 ID', async () => {
    const store = useNotifyStore();
    store.notificationList = [item('1')];
    store.unreadCount = 3;
    store.startListeningMessage();

    store.$reset();

    expect(mocks.close).toHaveBeenCalledOnce();
    expect(mocks.registerStopHandler).toHaveBeenLastCalledWith(null);
    expect(store.notificationList).toEqual([]);
    expect(store.unreadCount).toBe(0);
    expect(store.showDot).toBe(false);
    expect(store).not.toHaveProperty('readIds');
  });
});
