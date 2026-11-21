import type { NoticeList, SystemList, WorkflowList } from '@/api';
import type { SSEMessage } from '@/api/common';
import type { NotificationItem } from '@/layouts';

import { computed, ref } from 'vue';

import { getNotificationList } from '@/api';
import { SvgMessageUrl } from '@/icons';
import { $t } from '@/locales';
import { useNotifySse } from '@/utils/sse';
import dayjs from 'dayjs';
import { flattenDeep } from 'lodash-es';
import { defineStore } from 'pinia';

import { useAuthStore } from './auth';

function backNotificationToVbenNotification(
  m: NoticeList | SystemList | WorkflowList,
  readIds: (number | string)[],
) {
  const item: NotificationItem = {
    avatar: SvgMessageUrl,
    date: m.createTime,
    isRead: readIds.includes(m.messageId),
    message: m.message,
    title: $t('component.notice.title'),
    type: m.category,
    id: m.messageId,
    link: m.path,
    extra: m?.data,
  };
  return item;
}

function getSseNotificationCategory(m: SSEMessage) {
  if (m.source === 'workflow') {
    return 'workflow';
  }

  if (m.type === 'notice' || m.source === 'notice') {
    return 'notice';
  }

  return 'system';
}

function sseMessageToVbenNotification(m: SSEMessage): NotificationItem {
  const type = getSseNotificationCategory(m);

  return {
    avatar: SvgMessageUrl,
    date: dayjs(m.timestamp).format('YYYY-MM-DD HH:mm:ss'),
    extra: m.data,
    id: m.messageId,
    isRead: false,
    link: type === 'notice' ? undefined : m.path,
    message: m.message,
    title: $t('component.notice.title'),
    type,
  };
}

export const useNotifyStore = defineStore(
  'app-notify',
  () => {
    /**
     * 消息列表(非持久化 每次从接口获取)
     */
    const notificationList = ref<NotificationItem[]>([]);

    /**
     * 已读消息ID列表(持久化)
     */
    const readIds = ref<(number | string)[]>([]);

    /** SSE 连接句柄（页面生命周期内只建一次） */
    let sseHandle: null | { close: () => void } = null;
    let listening = false;

    function addReadId(messageId: number | string) {
      if (!readIds.value.includes(messageId)) {
        readIds.value.push(messageId);
      }
    }

    const unreadNotifications = computed(() => {
      return notificationList.value.filter((item) => !item.isRead);
    });

    /**
     * 合并消息并按时间倒序：按 messageId 去重（断线补拉与实时推送可能重叠）。
     * 后端 messageId 为 long，SSE 帧内是数字、消息盒子里是字符串，统一按字符串比较。
     */
    function mergeNotifications(items: NotificationItem[]) {
      if (items.length === 0) {
        return;
      }

      const merged = [...notificationList.value];
      const known = new Set(merged.map((item) => String(item.id)));
      for (const item of items) {
        const id = String(item.id);
        if (known.has(id)) {
          continue;
        }
        known.add(id);
        merged.push(item);
      }

      notificationList.value = merged.toSorted(
        (a, b) => dayjs(b.date).valueOf() - dayjs(a.date).valueOf(),
      );
    }

    /** 拉取服务端持久化消息（失败不阻断实时监听，重连后自动补拉） */
    async function refreshNotificationList() {
      try {
        const notificationResp = await getNotificationList();
        mergeNotifications(
          flattenDeep(Object.values(notificationResp ?? {})).map((m) =>
            backNotificationToVbenNotification(m, readIds.value),
          ),
        );
      } catch (error) {
        console.warn('[通知] 获取持久化消息失败，将在重连后补拉', error);
      }
    }

    function handleSseMessage(m: SSEMessage) {
      if (
        m?.messageId &&
        notificationList.value.some((item) => String(item.id) === String(m.messageId))
      ) {
        return;
      }

      window.notification.success({
        description: m.message,
        duration: 3,
        title: $t('component.notice.received'),
      });

      mergeNotifications([sseMessageToVbenNotification(m)]);
    }

    /** 服务端主动关闭连接（踢线/会话撤销）：提示并走既有登出流程 */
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

    function stopListeningMessage() {
      sseHandle?.close();
      sseHandle = null;
      listening = false;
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
        onKicked: () => handleSessionInvalid('当前账号已在其他位置登录'),
        onMessage: handleSseMessage,
        onReconnected: () => {
          void refreshNotificationList();
        },
        onRevoked: () => handleSessionInvalid('登录状态已失效，请重新登录'),
      });
      void refreshNotificationList();
    }

    /**
     * 设置全部已读
     */
    function setAllRead() {
      notificationList.value.forEach((item) => {
        if (!item.isRead) {
          item.isRead = true;
          addReadId(item.id);
        }
      });
    }

    /**
     * 设置单条消息已读
     * @param item 通知
     */
    function setRead(item: NotificationItem) {
      if (!item.isRead) {
        item.isRead = true;
        addReadId(item.id);
      }
    }

    /**
     * 清空全部消息
     */
    function clearAllMessage() {
      notificationList.value = [];
    }

    function removeMessage(item: NotificationItem) {
      notificationList.value = notificationList.value.filter(
        (i) => i.id !== item.id,
      );
    }

    function $reset() {
      stopListeningMessage();
      notificationList.value = [];
    }
    /**
     * 显示小圆点
     */
    const showDot = computed(() => unreadNotifications.value.length > 0);

    return {
      $reset,
      clearAllMessage,
      notificationList,
      readIds,
      setAllRead,
      setRead,
      showDot,
      startListeningMessage,
      stopListeningMessage,
      removeMessage,
      unreadNotifications,
    };
  },
  {
    persist: {
      pick: ['readIds'],
    },
  },
);
