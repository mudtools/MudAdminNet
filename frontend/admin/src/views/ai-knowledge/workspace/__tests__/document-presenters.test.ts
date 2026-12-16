import { describe, expect, it, vi } from 'vitest';

import {
  createDocumentPresenters,
  stageParams,
} from '../utils/document-presenters';

vi.mock('@mud/foundation', () => ({
  formatDateTime: (value: string) => value,
}));

const t = (key: string, params?: Record<string, unknown>) =>
  params ? `${key}:${JSON.stringify(params)}` : key;

function row(overrides: Record<string, unknown> = {}) {
  return {
    attempts: 0,
    cancelRequested: false,
    code: 'DOC20260001',
    enhanceNote: '增强说明',
    fileName: '制度.pdf',
    id: '1',
    indexGeneration: 1,
    indexProgress: 0,
    lastError: null,
    metaFieldsJson: null,
    ocrApplied: false,
    ocrMode: 'Enhanced',
    status: 'Ready',
    vectorSyncError: null,
    vectorSyncStatus: 'Synced',
    ...overrides,
  } as never;
}

describe('文档展示纯函数', () => {
  it('阶段映射到后端筛选参数', () => {
    expect(stageParams('ready')).toEqual({ status: 'Ready' });
    expect(stageParams('onlyFailed')).toEqual({ onlyFailed: true });
    expect(stageParams('all')).toEqual({});
    expect(stageParams()).toEqual({});
  });

  it('页码清单用顿号连接且忽略空段', () => {
    const presenters = createDocumentPresenters(t);
    expect(presenters.pageListText('2,,5,')).toBe('2、5');
    expect(presenters.pageListText(null)).toBe('');
  });

  it('OCR 档位缺省按 Enhanced 渲染', () => {
    const presenters = createDocumentPresenters(t);
    expect(presenters.ocrModeLabel(undefined)).toContain('ocrModeEnhanced');
    expect(presenters.ocrModeLabel('Vision')).toContain('ocrModeVision');
    expect(presenters.ocrModeLabel('Basic')).toContain('ocrModeBasic');
  });

  it('时间缺失回退占位符，有值时拆成日期与时刻', () => {
    const presenters = createDocumentPresenters(t);
    expect(presenters.formatTime(null)).toBe('-');
    expect(presenters.dateTimeParts('2026-12-01 08:30:00')).toEqual({
      date: '2026-12-01',
      time: '08:30:00',
    });
  });

  it('错误文案优先解析失败，其次向量同步失败', () => {
    const presenters = createDocumentPresenters(t);
    expect(presenters.documentError(row())).toBe('');
    expect(presenters.documentError(row({ vectorSyncError: '向量失败' }))).toBe(
      '向量失败',
    );
    expect(
      presenters.documentError(
        row({ lastError: '解析失败', vectorSyncError: '向量失败' }),
      ),
    ).toBe('解析失败');
  });

  it('文件名提示拼接代次并过滤空字段', () => {
    const tip = createDocumentPresenters(t).fileNameTip(
      row({ metaFieldsJson: '{"a":1}' }),
    );
    expect(tip).toContain('制度.pdf');
    expect(tip).toContain('generationLabel');
    expect(tip).toContain('metaFieldsLabel');
    expect(createDocumentPresenters(t).fileNameTip(row())).not.toContain(
      'metaFieldsLabel',
    );
  });

  it('取消入口只在待处理/处理中且未请求取消时出现', () => {
    const presenters = createDocumentPresenters(t);
    expect(presenters.canStartCancel(row({ status: 'Pending' }))).toBe(true);
    expect(presenters.canStartCancel(row({ status: 'Processing' }))).toBe(true);
    expect(
      presenters.canStartCancel(
        row({ cancelRequested: true, status: 'Processing' }),
      ),
    ).toBe(false);
    expect(presenters.canStartCancel(row({ status: 'Ready' }))).toBe(false);
  });

  it('进度条只在推进期展示', () => {
    const presenters = createDocumentPresenters(t);
    expect(
      presenters.showStageProgress(
        row({ status: 'Processing', vectorSyncStatus: 'Pending' }),
      ),
    ).toBe(true);
    expect(
      presenters.showStageProgress(
        row({ cancelRequested: true, status: 'Processing' }),
      ),
    ).toBe(false);
    expect(
      presenters.showStageProgress(
        row({ status: 'Ready', vectorSyncStatus: 'Syncing' }),
      ),
    ).toBe(true);
    expect(
      presenters.showStageProgress(
        row({ status: 'Ready', vectorSyncStatus: 'Synced' }),
      ),
    ).toBe(false);
  });

  it('阶段标签按 helpers 的阶段键生成 i18n key', () => {
    const presenters = createDocumentPresenters(t);
    const label = presenters.stageLabel(row());
    expect(label).toMatch(/^pages\.ai\.knowledge\./);
  });
});
