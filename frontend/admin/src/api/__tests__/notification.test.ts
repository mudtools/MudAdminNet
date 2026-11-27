import { beforeEach, describe, expect, it, vi } from 'vitest';

import {
  batchMarkNotificationsRead,
  getNotificationList,
  markNotificationRead,
} from '../core/notification';

const http = vi.hoisted(() => ({
  get: vi.fn(),
  post: vi.fn(),
  put: vi.fn(),
}));

vi.mock('@/runtime', () => ({
  runtime: { http },
}));

describe('管理端消息 API', () => {
  beforeEach(() => {
    vi.resetAllMocks();
  });

  it('按分类分页请求并保留正式消息盒子响应形状', async () => {
    const query = { category: 'workflow', pageNum: 2, pageSize: 20 } as const;
    const response = {
      hasMore: true,
      list: [
        {
          category: 'workflow',
          isRead: false,
          messageId: '1761400000000020001',
          title: '待办提醒',
        },
      ],
      unreadCount: 7,
    };
    http.get.mockResolvedValue(response);

    await expect(getNotificationList(query)).resolves.toBe(response);

    expect(http.get).toHaveBeenCalledWith('/resource/message/box', {
      params: query,
    });
    expect(response).not.toHaveProperty('noticeList');
    expect(response).not.toHaveProperty('systemList');
    expect(response).not.toHaveProperty('workflowList');
  });

  it('单条已读返回服务端 bool 且消息 ID 保持字符串', async () => {
    http.put.mockResolvedValue(false);

    await expect(markNotificationRead('9007199254740993')).resolves.toBe(false);

    expect(http.put).toHaveBeenCalledWith(
      '/resource/message/read/9007199254740993',
      undefined,
      { errorMessageMode: 'none' },
    );
  });

  it('批量已读返回实际影响条数', async () => {
    const messageIds = ['9007199254740993', '9007199254740994'];
    http.post.mockResolvedValue(1);

    await expect(batchMarkNotificationsRead(messageIds)).resolves.toBe(1);

    expect(http.post).toHaveBeenCalledWith(
      '/resource/message/read/batch',
      { messageIds },
      { errorMessageMode: 'none' },
    );
  });
});
