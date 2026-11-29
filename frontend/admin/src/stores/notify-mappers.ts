import type { NotificationMessage } from '@/api';
import type { NotificationItem, SSEMessage } from '@mud/contracts';

import { createLocalNotificationId } from '@mud/core/sse';
import { formatDateTime } from '@mud/foundation';
import { SvgMessageUrl } from '@mud/ui/icons';
import dayjs from 'dayjs';

/**
 * SSE 消息 → 铃铛分组（与后端 `SysMessageService.ResolveCategory` 口径一致）：
 * `workflow` 来源落「工作」；`notice` 类型/来源落「通知」；其余（含 `message + backend`）落「消息」。
 */
export function getSseNotificationCategory(
  m: SSEMessage,
): 'notice' | 'system' | 'workflow' {
  if (m.source === 'workflow') {
    return 'workflow';
  }

  if (m.type === 'notice' || m.source === 'notice') {
    return 'notice';
  }

  return 'system';
}

/**
 * 消息盒子条目 → 铃铛列表项。
 *
 * `fallbackTitle` 由调用方传入 i18n 文案：纯函数便于单测，也避免本模块耦合 i18n 初始化。
 * 服务端 `title` 为分组名（系统消息/通知公告消息/工作流消息），优先使用；
 * 缺失（历史数据）时回退到统一的「消息」。
 */
export function toNotificationItem(
  m: NotificationMessage,
  fallbackTitle: string,
): NotificationItem {
  return {
    avatar: SvgMessageUrl,
    date: formatDateTime(m.createTime ?? undefined) || '',
    isRead: m.isRead,
    message: m.message ?? m.content ?? '',
    title: m.title || fallbackTitle,
    type: m.category ?? 'system',
    id: m.messageId,
    link: m.path ?? undefined,
    extra: m.data,
  };
}

/**
 * SSE 实时帧 → 铃铛列表项（未落库消息没有 `messageId`，生成本地唯一 ID 参与去重）。
 */
export function sseMessageToNotificationItem(
  m: SSEMessage,
  fallbackTitle: string,
): NotificationItem {
  const type = getSseNotificationCategory(m);

  return {
    avatar: SvgMessageUrl,
    date: dayjs(m.timestamp).format('YYYY-MM-DD HH:mm:ss'),
    extra: m.data,
    // 未落库消息（LLM/在线消息/登录欢迎语）没有 messageId：复用 undefined 会被去重当成同一条
    id: m.messageId || createLocalNotificationId(),
    isRead: false,
    link: type === 'notice' ? undefined : m.path,
    message: m.message,
    title: m.title || fallbackTitle,
    type,
  };
}
