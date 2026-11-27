import { beforeEach, describe, expect, it, vi } from 'vitest';

import {
  aiAgentArchive,
  aiAgentCompare,
  aiAgentConfigSchema,
  aiAgentDiscardDraft,
  aiAgentRollback,
} from '../index';

const { del, get, post, put } = vi.hoisted(() => ({
  del: vi.fn(),
  get: vi.fn(),
  post: vi.fn(),
  put: vi.fn(),
}));

vi.mock('@/runtime', () => ({
  runtime: {
    http: {
      deleteWithMsg: del,
      get,
      postWithMsg: post,
      putWithMsg: put,
    },
  },
}));

describe('智能体版本操作 API', () => {
  beforeEach(() => {
    del.mockReset();
    get.mockReset();
    post.mockReset();
    put.mockReset();
  });

  it('读取服务端草稿配置 Schema', async () => {
    await aiAgentConfigSchema();

    expect(get).toHaveBeenCalledWith('/ai/agent/config-schema');
  });

  it('对比同一智能体的两个版本', async () => {
    await aiAgentCompare(11, 12);

    expect(get).toHaveBeenCalledWith('/ai/agent/compare', {
      params: { baseVersionId: 11, targetVersionId: 12 },
    });
  });

  it('回滚时传递源版本与智能体乐观锁版本', async () => {
    const payload = { agentVersion: 3, sourceVersionId: 12 };
    await aiAgentRollback(11, payload);

    expect(post).toHaveBeenCalledWith('/ai/agent/11/rollback', payload);
  });

  it('归档时传递目标版本与版本乐观锁版本', async () => {
    const payload = { agentVersionId: 12, version: 4 };
    await aiAgentArchive(11, payload);

    expect(put).toHaveBeenCalledWith('/ai/agent/11/archive', payload);
  });

  it('丢弃草稿时传递目标版本与版本乐观锁版本', async () => {
    const payload = { agentVersionId: 12, version: 4 };
    await aiAgentDiscardDraft(11, payload);

    expect(del).toHaveBeenCalledWith('/ai/agent/11/draft', payload);
  });
});
