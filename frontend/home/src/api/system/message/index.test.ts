import { beforeEach, describe, expect, it, vi } from 'vitest';

import { batchMarkMessageRead, getMessageBox, markMessageRead } from './index';

const http = vi.hoisted(() => ({
  get: vi.fn(),
  post: vi.fn(),
  put: vi.fn(),
}));

vi.mock('@/runtime', () => ({
  runtime: { http },
}));

const messageId = '1761400000000020001';

describe('业务端消息 API', () => {
  beforeEach(() => {
    vi.resetAllMocks();
  });

  it('消息分页传递分类与页码并保留字符串未读数', async () => {
    const params = { category: 'workflow', pageNum: 2, pageSize: 20 } as const;
    const page = { hasMore: true, list: [], unreadCount: '7' };
    http.get.mockResolvedValue(page);

    await expect(getMessageBox(params)).resolves.toBe(page);

    expect(http.get).toHaveBeenCalledWith('/resource/message/box', { params });
  });

  it('单条已读使用 PUT 且 Snowflake ID 保持字符串', async () => {
    http.put.mockResolvedValue(false);

    await expect(markMessageRead(messageId)).resolves.toBe(false);

    expect(http.put).toHaveBeenCalledWith(
      `/resource/message/read/${messageId}`,
    );
    expect(typeof messageId).toBe('string');
  });

  it('批量已读传递字符串 ID 数组并返回影响条数', async () => {
    const messageIds = [messageId, '1761400000000020002'];
    http.post.mockResolvedValue(1);

    await expect(batchMarkMessageRead(messageIds)).resolves.toBe(1);

    expect(http.post).toHaveBeenCalledWith('/resource/message/read/batch', {
      messageIds,
    });
    expect(messageIds.every((id) => typeof id === 'string')).toBe(true);
  });
});
