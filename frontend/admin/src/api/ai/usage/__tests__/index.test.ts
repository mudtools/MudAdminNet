import { beforeEach, describe, expect, it, vi } from 'vitest';

import { aiUsageOverview, aiUsageRecords } from '../index';

const { get } = vi.hoisted(() => ({ get: vi.fn() }));

vi.mock('@/runtime', () => ({
  runtime: { http: { get } },
}));

describe('AI 用量 API', () => {
  beforeEach(() => {
    get.mockReset();
  });

  it('读取用量总览', async () => {
    await aiUsageOverview(30);

    expect(get).toHaveBeenCalledWith('/ai/usage/overview', {
      params: { days: 30 },
    });
  });

  it('按模型与场景分页读取用量明细', async () => {
    await aiUsageRecords({
      days: 7,
      modelKey: 'm1',
      pageNum: 2,
      pageSize: 20,
      scene: 'chat',
    });

    expect(get).toHaveBeenCalledWith('/ai/usage/records', {
      params: {
        days: 7,
        modelKey: 'm1',
        pageNum: 2,
        pageSize: 20,
        scene: 'chat',
      },
    });
  });
});
