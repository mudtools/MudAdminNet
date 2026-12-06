import { describe, expect, it } from 'vitest';

import {
  countFailed,
  countReady,
  countSyncing,
  formatSize,
  statusColor,
  statusText,
  vectorSyncColor,
  vectorSyncText,
} from '../helpers';

/** 直出 key，便于断言映射到哪个 i18n key */
const t = ((key: string) => key) as unknown as (
  key: string,
  params?: Record<string, unknown>,
) => string;

function doc(partial: Record<string, unknown>) {
  return {
    id: 1,
    fileName: 'f.txt',
    fileSize: 1,
    status: 'Ready',
    vectorSyncStatus: 'Synced',
    ...partial,
  } as never;
}

describe('文档状态文案与配色', () => {
  it('statusText 覆盖四种文档状态', () => {
    expect(statusText(t, 'Failed')).toBe(
      'pages.system.aiKnowledge.statusFailed',
    );
    expect(statusText(t, 'Processing')).toBe(
      'pages.system.aiKnowledge.statusProcessing',
    );
    expect(statusText(t, 'Ready')).toBe('pages.system.aiKnowledge.statusReady');
    expect(statusText(t, 'Pending')).toBe(
      'pages.system.aiKnowledge.statusPending',
    );
  });

  it('statusColor 文档状态配色', () => {
    expect(statusColor('Failed')).toBe('red');
    expect(statusColor('Processing')).toBe('blue');
    expect(statusColor('Ready')).toBe('green');
    expect(statusColor('Pending')).toBe('gold');
  });

  it('vectorSyncText 覆盖四种向量同步状态', () => {
    expect(vectorSyncText(t, 'Failed')).toBe(
      'pages.system.aiKnowledge.vectorFailed',
    );
    expect(vectorSyncText(t, 'Synced')).toBe(
      'pages.system.aiKnowledge.vectorSynced',
    );
    expect(vectorSyncText(t, 'Syncing')).toBe(
      'pages.system.aiKnowledge.vectorSyncing',
    );
    expect(vectorSyncText(t, 'Pending')).toBe(
      'pages.system.aiKnowledge.vectorPending',
    );
  });

  it('vectorSyncColor 关键回归：Synced 必须是绿色而非警告金', () => {
    expect(vectorSyncColor('Synced')).toBe('green');
    expect(vectorSyncColor('Syncing')).toBe('blue');
    expect(vectorSyncColor('Failed')).toBe('red');
    expect(vectorSyncColor('Pending')).toBe('gold');
  });

  it('formatSize 按量级分级', () => {
    expect(formatSize(512)).toBe('512 B');
    expect(formatSize(2048)).toBe('2.0 KB');
    expect(formatSize(2 * 1024 * 1024)).toBe('2.0 MB');
  });
});

describe('文档计数派生（与后端 AiKnowledgeVo 同口径）', () => {
  it('countFailed 统计 status 失败或向量失败', () => {
    const docs = [
      doc({ status: 'Failed' }),
      doc({ status: 'Ready', vectorSyncStatus: 'Failed' }),
      doc({ status: 'Ready', vectorSyncStatus: 'Synced' }),
    ];
    expect(countFailed(docs)).toBe(2);
  });

  it('countSyncing 统计索引中或向量同步中', () => {
    const docs = [
      doc({ status: 'Pending' }),
      doc({ status: 'Processing' }),
      doc({ status: 'Ready', vectorSyncStatus: 'Syncing' }),
      doc({ status: 'Ready', vectorSyncStatus: 'Pending' }),
      doc({ status: 'Ready', vectorSyncStatus: 'Synced' }),
    ];
    expect(countSyncing(docs)).toBe(4);
  });

  it('countReady 仅统计 status 就绪', () => {
    const docs = [
      doc({ status: 'Ready' }),
      doc({ status: 'Processing' }),
      doc({ status: 'Failed' }),
    ];
    expect(countReady(docs)).toBe(1);
  });
});
