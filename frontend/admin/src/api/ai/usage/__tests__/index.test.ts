import { beforeEach, describe, expect, it, vi } from 'vitest';

import {
  aiFeedbackList,
  aiFeedbackOverview,
  aiUsageOverview,
  aiUsageRecords,
} from '../index';

const { get } = vi.hoisted(() => ({ get: vi.fn() }));

vi.mock('@/runtime', () => ({
  runtime: { http: { get } },
}));

describe('AI 用量 API', () => {
  beforeEach(() => {
    get.mockReset();
  });

  it('读取用量总览（默认模型维度）', async () => {
    await aiUsageOverview({ days: 30 });

    expect(get).toHaveBeenCalledWith('/ai/usage/overview', {
      params: { days: 30 },
    });
  });

  it('按用户维度读取用量总览', async () => {
    await aiUsageOverview({ dimension: 'user', days: 7 });

    expect(get).toHaveBeenCalledWith('/ai/usage/overview', {
      params: { days: 7, dimension: 'user' },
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

  it('读取回答反馈总览（默认近 7 天）', async () => {
    await aiFeedbackOverview();

    expect(get).toHaveBeenCalledWith('/ai/feedback/overview', {
      params: { days: 7 },
    });
  });

  it('读取回答反馈明细（默认第 1 页 20 条）', async () => {
    await aiFeedbackList();

    expect(get).toHaveBeenCalledWith('/ai/feedback/list', {
      params: { pageNum: 1, pageSize: 20 },
    });
  });

  it('回答反馈明细透传筛选并忽略空值，显式时间区间与回退窗口共存', async () => {
    await aiFeedbackList({
      agentId: 3,
      beginTime: '2026-12-01T00:00:00.000Z',
      days: 30,
      endTime: null,
      modelKey: 'm1',
      rating: 'bad',
      reasonTag: 'incorrect',
    });

    expect(get).toHaveBeenCalledWith('/ai/feedback/list', {
      params: {
        agentId: 3,
        beginTime: '2026-12-01T00:00:00.000Z',
        days: 30,
        modelKey: 'm1',
        pageNum: 1,
        pageSize: 20,
        rating: 'bad',
        reasonTag: 'incorrect',
      },
    });
  });
});
