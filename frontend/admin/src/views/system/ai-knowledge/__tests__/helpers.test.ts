import { describe, expect, it } from 'vitest';

import {
  documentStageOf,
  formatSize,
  pickReprocessableDocuments,
} from '../helpers';

describe('文档处理阶段派生（PRD-10 附录 A）', () => {
  it.each([
    // status, vectorSyncStatus, key, color
    ['Failed', 'Failed', 'stageFailed', 'red'],
    ['Failed', 'Synced', 'stageFailed', 'red'],
    ['Ready', 'Failed', 'stageFailed', 'red'],
    ['Processing', 'Failed', 'stageFailed', 'red'],
    ['Ready', 'Synced', 'stageReady', 'green'],
    ['Ready', 'Syncing', 'stageVectorizing', 'blue'],
    ['Ready', 'Pending', 'stageVectorPending', 'blue'],
    ['Processing', 'Pending', 'stageChunking', 'blue'],
    ['Processing', 'Syncing', 'stageChunking', 'blue'],
    ['Pending', 'Pending', 'stagePending', 'default'],
    ['Pending', 'Synced', 'stagePending', 'default'],
  ])(
    'status=%s vectorSyncStatus=%s → %s(%s)',
    (status, vectorSyncStatus, key, color) => {
      expect(documentStageOf(status, vectorSyncStatus)).toEqual({ color, key });
    },
  );

  it('失败优先于其他任意组合', () => {
    expect(documentStageOf('Processing', 'Failed').key).toBe('stageFailed');
    expect(documentStageOf('Failed', 'Syncing').key).toBe('stageFailed');
  });
});

describe('批量重新索引候选过滤', () => {
  it('只保留可召回与解析失败，忽略待处理/处理中', () => {
    const rows = [
      { id: 1, status: 'Ready' },
      { id: 2, status: 'Failed' },
      { id: 3, status: 'Pending' },
      { id: 4, status: 'Processing' },
    ];

    expect(pickReprocessableDocuments(rows).map((row) => row.id)).toEqual([
      1, 2,
    ]);
  });
});

describe('formatSize 按量级分级', () => {
  it('分级输出 B / KB / MB', () => {
    expect(formatSize(512)).toBe('512 B');
    expect(formatSize(2048)).toBe('2.0 KB');
    expect(formatSize(2 * 1024 * 1024)).toBe('2.0 MB');
  });
});
