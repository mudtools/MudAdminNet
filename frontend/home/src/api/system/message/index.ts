import { runtime } from '@/runtime';

export type MessageCategory = 'notice' | 'system' | 'workflow';

export interface MessageBoxParams {
  category: MessageCategory;
  pageNum: number;
  pageSize: number;
}

export interface SysMessageVo {
  category: MessageCategory | null;
  content: null | string;
  createTime: null | string;
  data: unknown;
  isRead: boolean;
  message: null | string;
  messageId: string;
  path: null | string;
  readAt: null | string;
  source: null | string;
  title: null | string;
  type: null | string;
}

export interface SysMessageBoxVo {
  hasMore: boolean;
  list: SysMessageVo[];
  unreadCount: number | string;
}

export function getMessageBox(
  params: MessageBoxParams,
): Promise<SysMessageBoxVo> {
  return runtime.http.get<SysMessageBoxVo>('/resource/message/box', { params });
}

export function markMessageRead(messageId: string): Promise<boolean> {
  return runtime.http.put<boolean>(
    `/resource/message/read/${encodeURIComponent(messageId)}`,
  );
}

export function batchMarkMessageRead(messageIds: string[]): Promise<number> {
  return runtime.http.post<number>('/resource/message/read/batch', {
    messageIds,
  });
}
