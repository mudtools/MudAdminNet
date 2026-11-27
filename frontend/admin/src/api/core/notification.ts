import { runtime } from '@/runtime';

export type NotificationCategory = 'notice' | 'system' | 'workflow';

export interface NotificationQuery {
  category: NotificationCategory;
  pageNum: number;
  pageSize: number;
}

export interface NotificationMessage {
  category?: NotificationCategory | null;
  content?: null | string;
  createTime?: null | string;
  data?: unknown;
  isRead: boolean;
  message?: null | string;
  messageId: string;
  path?: null | string;
  readAt?: null | string;
  source?: null | string;
  title?: null | string;
  type?: null | string;
}

export interface NotificationResp {
  hasMore: boolean;
  list: NotificationMessage[];
  unreadCount: number | string;
}

/** 按分类分页拉取消息盒子 */
export function getNotificationList(query: NotificationQuery) {
  return runtime.http.get<NotificationResp>('/resource/message/box', {
    params: query,
  });
}

/** 单条已读，返回服务端是否首次标记已读 */
export function markNotificationRead(messageId: string) {
  return runtime.http.put<boolean>(
    `/resource/message/read/${encodeURIComponent(messageId)}`,
    undefined,
    { errorMessageMode: 'none' },
  );
}

/** 批量已读，返回服务端实际影响条数 */
export function batchMarkNotificationsRead(messageIds: string[]) {
  return runtime.http.post<number>(
    '/resource/message/read/batch',
    {
      messageIds,
    },
    { errorMessageMode: 'none' },
  );
}
