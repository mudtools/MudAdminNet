import type { NotificationCategory, NotificationMessage } from '@/api';
import type { NotificationItem, SSEMessage } from '@mud/contracts';

import { computed, ref } from 'vue';

import {
  batchMarkNotificationsRead,
  getNotificationList,
  markNotificationRead,
} from '@/api';
import { $t } from '@/locales';
import { runtime } from '@/runtime';
import { useNotifySse } from '@/utils/sse';
import { mergeNotificationItems } from '@mud/core/sse';
import { defineStore } from 'pinia';

import { useAuthStore } from './auth';
import { useDictStore } from './dict';
import {
  sseMessageToNotificationItem,
  toNotificationItem,
} from './notify-mappers';

const messageCategories: NotificationCategory[] = [
  'notice',
  'system',
  'workflow',
];
const messagePageSize = 20;

export const useNotifyStore = defineStore('app-notify', () => {
  /** 消息列表（非持久化，每次从接口获取） */
  const notificationList = ref<NotificationItem[]>([]);
  /** 服务端三个分类的未读总数 */
  const unreadCount = ref(0);

  /** SSE 连接句柄（页面生命周期内只建一次） */
  let sseHandle: null | { close: () => void } = null;
  let listening = false;

  const unreadNotifications = computed(() => {
    return notificationList.value.filter((item) => !item.isRead);
  });

  /**
   * 合并消息并按时间倒序：服务端条目覆盖同 ID 的本地状态，保留未落库 SSE 条目。
   * 后端 messageId 为 long，SSE 帧与消息盒子统一按字符串比较。
   */
  function mergeNotifications(items: NotificationItem[]) {
    const incomingIds = new Set(items.map((item) => String(item.id)));
    const retained = notificationList.value.filter(
      (item) => !incomingIds.has(String(item.id)),
    );
    notificationList.value = mergeNotificationItems(retained, items);
  }

  /** 拉取三个分类的首屏消息，并以服务端 unreadCount 为未读权威值 */
  async function refreshNotificationList() {
    try {
      const pages = await Promise.all(
        messageCategories.map((category) =>
          getNotificationList({
            category,
            pageNum: 1,
            pageSize: messagePageSize,
          }),
        ),
      );
      const messages = pages.flatMap((page) =>
        Array.isArray(page.list) ? page.list : [],
      );
      mergeNotifications(
        messages.map((message: NotificationMessage) =>
          toNotificationItem(message, $t('component.notice.title')),
        ),
      );
      unreadCount.value = pages.reduce(
        (total, page) => total + Number(page.unreadCount ?? 0),
        0,
      );
    } catch (error) {
      console.warn('[通知] 获取持久化消息失败，将在重连后补拉', error);
    }
  }

  function handleSseMessage(m: SSEMessage) {
    if (
      m?.messageId &&
      notificationList.value.some(
        (item) => String(item.id) === String(m.messageId),
      )
    ) {
      return;
    }

    window.notification.success({
      description: m.message,
      duration: 3,
      title: $t('component.notice.received'),
    });

    mergeNotifications([
      sseMessageToNotificationItem(m, $t('component.notice.title')),
    ]);
    if (m.messageId) {
      void refreshNotificationList();
    }
  }

  /** 服务端撤销会话（强制下线/登出/停用/改密/令牌过期）：提示并走既有登出流程 */
  function handleSessionInvalid(description: string) {
    stopListeningMessage();
    window.notification.warning({
      description,
      duration: 5,
      title: $t('component.notice.title'),
    });
    // 已被强制下线：登出接口可能返回 401，属预期，交由登出流程的 finally 跳登录页
    void useAuthStore()
      .logout(false)
      .catch(() => {});
  }

  /**
   * 连接被服务端关闭（`kicked`）：同标识重连的幂等替换，或超出单用户连接上限。
   * 只停本标签的推送，**不登出** —— 登出会撤销令牌，把该账号的全部标签与全部节点一起踢下线。
   */
  function handleConnectionStopped(reason?: string, description?: string) {
    stopListeningMessage();
    if (description) {
      window.notification.warning({
        description,
        duration: 5,
        title: $t('component.notice.title'),
      });
    }
    console.warn('[通知] SSE 连接已被服务端替换，本页推送已停止', reason);
  }

  function stopListeningMessage() {
    sseHandle?.close();
    sseHandle = null;
    listening = false;
    runtime.sse.registerStopHandler(null);
  }

  /**
   * 开始监听sse消息 & 从后端获取持久化消息
   * 幂等：布局组件重复挂载不会建立第二条连接（多标签由 connectionId 区分）。
   */
  function startListeningMessage() {
    if (listening) {
      return;
    }
    listening = true;

    // 先建监听、后拉历史：拉取失败或较慢都不会丢失期间推送的消息
    sseHandle = useNotifySse({
      onKicked: (reason) => {
        // 超限淘汰才需要提示用户；同标识重连的替换是正常事件（旧连接已被新连接取代）
        handleConnectionStopped(
          reason,
          reason === 'too-many-connections'
            ? '打开的页面过多，本页消息推送已暂停，关闭多余页面后刷新即可恢复'
            : undefined,
        );
      },
      onDictChanged: (types, version) => {
        useDictStore().applyDictChanged(types, version);
      },
      onMessage: handleSseMessage,
      onReconnected: () => {
        void refreshNotificationList();
      },
      onRevoked: () => handleSessionInvalid('登录状态已失效，请重新登录'),
    });
    // 主动登出前先摘除本地监听（登出会触发服务端 session-revoked 广播，见 sse/lifecycle.ts）
    runtime.sse.registerStopHandler(stopListeningMessage);
    void refreshNotificationList();
  }

  /** 单条已读后重新拉取，以服务端状态和未读数为准 */
  async function setRead(item: NotificationItem) {
    if (item.isRead) {
      return true;
    }
    const messageId = String(item.id);
    if (messageId.startsWith('sse-local-')) {
      item.isRead = true;
      return true;
    }
    try {
      // false 表示该消息此前已被标记，两种返回都应以服务端已读状态刷新。
      await markNotificationRead(messageId);
      item.isRead = true;
      await refreshNotificationList();
      return true;
    } catch (error) {
      console.warn('[通知] 标记单条消息已读失败', error);
      return false;
    }
  }

  /** 批量已读后重新拉取，部分成功时不得按请求数量猜测本地状态 */
  async function setAllRead() {
    const messageIds = unreadNotifications.value
      .filter((item) => !String(item.id).startsWith('sse-local-'))
      .map((item) => String(item.id));
    if (messageIds.length === 0) {
      return true;
    }
    try {
      const affected = await batchMarkNotificationsRead(messageIds);
      if (Number(affected) === messageIds.length) {
        notificationList.value.forEach((item) => {
          if (messageIds.includes(String(item.id))) {
            item.isRead = true;
          }
        });
      }
      await refreshNotificationList();
      return true;
    } catch (error) {
      console.warn('[通知] 批量标记消息已读失败', error);
      return false;
    }
  }

  function $reset() {
    stopListeningMessage();
    notificationList.value = [];
    unreadCount.value = 0;
  }

  /** 服务端未读数优先，未落库 SSE 消息仅影响本页圆点 */
  const showDot = computed(
    () => unreadCount.value > 0 || unreadNotifications.value.length > 0,
  );

  return {
    $reset,
    notificationList,
    refreshNotificationList,
    setAllRead,
    setRead,
    showDot,
    startListeningMessage,
    stopListeningMessage,
    unreadCount,
    unreadNotifications,
  };
});
