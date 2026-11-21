import type { NoticeList, SystemList, WorkflowList } from '@/api';
import type { SSEMessage } from '@/api/common';
import type { NotificationItem } from '@/layouts';

import { computed, ref } from 'vue';

import { getNotificationList } from '@/api';
import { SvgMessageUrl } from '@/icons';
import { $t } from '@/locales';
import {
  createLocalNotificationId,
  mergeNotificationItems,
  registerSseStopHandler,
  useNotifySse,
} from '@/utils/sse';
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
    // 未落库消息（LLM/在线消息）没有 messageId：复用 undefined 会被去重当成同一条，故生成本地唯一 ID
    id: m.messageId || createLocalNotificationId(),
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
      notificationList.value = mergeNotificationItems(
        notificationList.value,
        items,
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
      registerSseStopHandler(null);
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
        onMessage: handleSseMessage,
        onReconnected: () => {
          void refreshNotificationList();
        },
        onRevoked: () => handleSessionInvalid('登录状态已失效，请重新登录'),
      });
      // 主动登出前先摘除本地监听（登出会触发服务端 session-revoked 广播，见 sse/lifecycle.ts）
      registerSseStopHandler(stopListeningMessage);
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
