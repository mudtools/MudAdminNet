import { beforeEach, describe, expect, it, vi } from 'vitest';

import {
  aiMemoryBatchRemove,
  aiMemoryCreate,
  aiMemoryList,
  aiMemoryQuota,
  aiMemoryRemove,
  aiMemoryUpdate,
} from '../index';

const http = vi.hoisted(() => ({
  deleteWithMsg: vi.fn(),
  get: vi.fn(),
  post: vi.fn(),
  putWithMsg: vi.fn(),
}));

vi.mock('@/runtime', () => ({ runtime: { http } }));

describe('AI 记忆接口', () => {
  beforeEach(() => {
    vi.clearAllMocks();
  });

  it('分页查询透传 pageNum/pageSize/keyword/memoryType/status', () => {
    http.get.mockResolvedValue({ rows: [], total: 0 });
    void aiMemoryList({
      keyword: 'x',
      memoryType: 'fact',
      pageNum: 1,
      pageSize: 20,
      status: 'active',
    });
    expect(http.get).toHaveBeenCalledWith('/ai/memory/list', {
      params: {
        keyword: 'x',
        memoryType: 'fact',
        pageNum: 1,
        pageSize: 20,
        status: 'active',
      },
    });
  });

  it('配额查询 GET /ai/memory/quota', () => {
    http.get.mockResolvedValue({ limit: 500, used: 1 });
    void aiMemoryQuota();
    expect(http.get).toHaveBeenCalledWith('/ai/memory/quota');
  });

  it('新增 POST /ai/memory 返回 {id,merged}', () => {
    http.post.mockResolvedValue({ id: '1', merged: true });
    void aiMemoryCreate({
      content: '内容',
      memoryType: 'fact',
    });
    expect(http.post).toHaveBeenCalledWith('/ai/memory', {
      content: '内容',
      memoryType: 'fact',
    });
  });

  it('更正 PUT /ai/memory/{id}', () => {
    http.putWithMsg.mockResolvedValue(true);
    void aiMemoryUpdate('9', { content: '新内容' });
    expect(http.putWithMsg).toHaveBeenCalledWith('/ai/memory/9', {
      content: '新内容',
    });
  });

  it('单条遗忘 DELETE /ai/memory/{id}', () => {
    http.deleteWithMsg.mockResolvedValue(true);
    void aiMemoryRemove(7);
    expect(http.deleteWithMsg).toHaveBeenCalledWith('/ai/memory/7');
  });

  it('批量遗忘 DELETE /ai/memory/batch 带 ids', () => {
    http.deleteWithMsg.mockResolvedValue(2);
    void aiMemoryBatchRemove([1, 2]);
    expect(http.deleteWithMsg).toHaveBeenCalledWith('/ai/memory/batch', {
      ids: [1, 2],
    });
  });
});
