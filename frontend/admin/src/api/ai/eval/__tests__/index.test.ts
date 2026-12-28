import { beforeEach, describe, expect, it, vi } from 'vitest';

import {
  aiEvalBatchRun,
  aiEvalCheckpoints,
  aiEvalCreateFromRuns,
  aiEvalDiff,
  aiEvalForkCheckpoint,
  aiEvalRunDetail,
  aiEvalSetDetail,
  aiEvalSetRuns,
  aiEvalSets,
  aiEvalSourceRuns,
  aiEvalTimeline,
} from '../index';

const { get, postWithMsg } = vi.hoisted(() => ({
  get: vi.fn(),
  postWithMsg: vi.fn(),
}));

vi.mock('@/runtime', () => ({
  runtime: {
    http: {
      get,
      postWithMsg,
    },
  },
}));

describe('回归评测 API', () => {
  beforeEach(() => {
    get.mockReset();
    postWithMsg.mockReset();
  });

  it('读取评测集列表（默认上限 100）', async () => {
    await aiEvalSets();

    expect(get).toHaveBeenCalledWith('/ai/orchestration/eval/sets', {
      params: { limit: 100 },
    });
  });

  it('读取评测集详情', async () => {
    await aiEvalSetDetail(123);

    expect(get).toHaveBeenCalledWith('/ai/orchestration/eval/sets/123');
  });

  it('由生产轨迹创建评测集', async () => {
    const payload = {
      agentId: 1,
      agentVersionId: 2,
      name: '回归集',
      sourceRunIds: [10, 11],
      threshold: 0.7,
    };
    await aiEvalCreateFromRuns(payload);

    expect(postWithMsg).toHaveBeenCalledWith(
      '/ai/orchestration/eval/sets/from-runs',
      payload,
    );
  });

  it('按策略批跑评测集（携带回放模式）', async () => {
    await aiEvalBatchRun(9, {
      strategies: [
        { replayMode: 'recorded', label: 'baseline', modelKey: 'gpt' },
      ],
    });

    expect(postWithMsg).toHaveBeenCalledWith(
      '/ai/orchestration/eval/sets/9/runs',
      {
        strategies: [
          { replayMode: 'recorded', label: 'baseline', modelKey: 'gpt' },
        ],
      },
    );
  });

  it('查询运行检查点摘要', async () => {
    await aiEvalCheckpoints(789);

    expect(get).toHaveBeenCalledWith(
      '/ai/orchestration/eval/replay/checkpoints',
      { params: { runId: 789 } },
    );
  });

  it('从检查点分叉新运行', async () => {
    const payload = {
      checkpointId: 55,
      nodeOutputs: { node_a: { content: 'ok' } },
      runId: 789,
      variables: { topic: 'v2' },
    };
    await aiEvalForkCheckpoint(payload);

    expect(postWithMsg).toHaveBeenCalledWith(
      '/ai/orchestration/eval/replay/fork',
      payload,
    );
  });

  it('读取评测运行报告', async () => {
    await aiEvalRunDetail(456);

    expect(get).toHaveBeenCalledWith('/ai/orchestration/eval/runs/456');
  });

  it('读取评测集的运行记录（默认不限量参数）', async () => {
    await aiEvalSetRuns(9);

    expect(get).toHaveBeenCalledWith('/ai/orchestration/eval/sets/9/runs', {
      params: undefined,
    });
  });

  it('读取评测集的运行记录（带上限）', async () => {
    await aiEvalSetRuns(9, 5);

    expect(get).toHaveBeenCalledWith('/ai/orchestration/eval/sets/9/runs', {
      params: { limit: 5 },
    });
  });

  it('拉取时间线（默认全量）', async () => {
    await aiEvalTimeline(789);

    expect(get).toHaveBeenCalledWith('/ai/orchestration/eval/replay/timeline', {
      params: { runId: 789 },
    });
  });

  it('按 seq 增量拉取时间线', async () => {
    await aiEvalTimeline(789, 42);

    expect(get).toHaveBeenCalledWith('/ai/orchestration/eval/replay/timeline', {
      params: { afterSeq: 42, runId: 789 },
    });
  });

  it('对比两次运行', async () => {
    await aiEvalDiff(1, 2);

    expect(get).toHaveBeenCalledWith('/ai/orchestration/eval/replay/diff', {
      params: { leftRunId: 1, rightRunId: 2 },
    });
  });

  it('按智能体拉取生产运行候选', async () => {
    await aiEvalSourceRuns({ agentId: 3 });

    expect(get).toHaveBeenCalledWith('/ai/orchestration/eval/source-runs', {
      params: { agentId: 3 },
    });
  });
});
