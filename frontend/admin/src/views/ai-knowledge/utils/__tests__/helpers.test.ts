import { pickImportableDocuments } from '@/components/selectors';
import { describe, expect, it } from 'vitest';

import {
  canDownloadOriginal,
  documentSourceOf,
  documentStageOf,
  formatSize,
  hasPendingProofreadSync,
  pickReprocessableDocuments,
} from '../helpers';

describe('文档处理阶段派生', () => {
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
    ['Cancelled', 'Failed', 'stageCancelled', 'default'],
    ['Cancelled', 'Synced', 'stageCancelled', 'default'],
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

  it('已取消是终态，优先于失败/就绪；处理中带取消请求派生为取消中', () => {
    expect(documentStageOf('Cancelled', 'Failed').key).toBe('stageCancelled');
    expect(documentStageOf('Processing', 'Pending', true)).toEqual({
      color: 'orange',
      key: 'stageCancelling',
    });
    expect(documentStageOf('Processing', 'Pending', false).key).toBe(
      'stageChunking',
    );
    // 取消标志只在处理中生效，就绪文档忽略该标志
    expect(documentStageOf('Ready', 'Synced', true).key).toBe('stageReady');
  });
});

describe('批量重新索引候选过滤', () => {
  it('只保留可召回、解析失败与已取消，忽略待处理/处理中', () => {
    const rows = [
      { id: 1, status: 'Ready' },
      { id: 2, status: 'Failed' },
      { id: 3, status: 'Pending' },
      { id: 4, status: 'Processing' },
      { id: 5, status: 'Cancelled' },
    ];

    expect(pickReprocessableDocuments(rows).map((row) => row.id)).toEqual([
      1, 2, 5,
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

describe('原文下载按钮显隐', () => {
  it.each([
    // status, canDownloadOriginal, expected
    ['Ready', true, true],
    ['Ready', false, false],
    ['Ready', undefined, false],
    ['Processing', true, false],
    ['Failed', true, false],
  ])(
    'status=%s canDownloadOriginal=%s → %s',
    (status, canDownload, expected) => {
      expect(
        canDownloadOriginal({
          canDownloadOriginal: canDownload as boolean | undefined,
          status: status as string,
        }),
      ).toBe(expected);
    },
  );
});

describe('从文档中心挑选候选文档', () => {
  const rows = [
    { allowedActions: ['edit'], id: '1', knowledgeImports: [] },
    {
      allowedActions: ['edit'],
      id: '2',
      knowledgeImports: [{ knowledgeId: '77' }],
    },
    { allowedActions: [], id: '3', knowledgeImports: [] },
    {
      allowedActions: ['view'],
      id: '4',
      knowledgeImports: [{ knowledgeId: '88' }],
    },
  ];

  it('按（文档, 库）对三分类，已导入优先于无编辑权限', () => {
    const groups = pickImportableDocuments(rows, '77');

    expect(groups.selectable.map((row) => row.id)).toEqual(['1']);
    expect(groups.imported.map((row) => row.id)).toEqual(['2']);
    // 无 edit 但未导入到本库 → 无编辑权限；导入到其他库不影响本库可选性
    expect(groups.noEdit.map((row) => row.id)).toEqual(['3', '4']);
  });

  it('已导入且无编辑权限时只计入已导入', () => {
    const groups = pickImportableDocuments(
      [
        {
          allowedActions: [],
          id: '5',
          knowledgeImports: [{ knowledgeId: '77' }],
        },
      ],
      '77',
    );

    expect(groups.imported.map((row) => row.id)).toEqual(['5']);
    expect(groups.noEdit).toHaveLength(0);
  });
});

describe('来源展示', () => {
  it.each([
    [{ sourceDocumentId: null }, { key: 'sourceDirect' }],
    [{}, { key: 'sourceDirect' }],
    [
      { sourceDocumentId: '902' },
      { documentId: '902', key: 'sourceDocumentCenter' },
    ],
  ])('%o → %o', (row, expected) => {
    expect(
      documentSourceOf(row as { sourceDocumentId?: null | string }),
    ).toEqual(expected);
  });
});

describe('校对同步态轮询判定', () => {
  it.each([
    [[{ proofreadSyncStatus: 'idle' }], false],
    [[{ proofreadSyncStatus: 'pending' }], true],
    [[{ proofreadSyncStatus: 'processing' }], true],
    [[{ proofreadSyncStatus: 'syncing' }], true],
    [[{ hasActiveProofread: true }], true],
    [[{ proofreadSyncStatus: 'failed' }], false],
  ])('%o → %s', (rows, expected) => {
    expect(hasPendingProofreadSync(rows)).toBe(expected);
  });
});
