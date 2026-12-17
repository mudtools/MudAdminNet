import type { AiKnowledgeDocument } from '@/api/ai/knowledge/model';
import type { PageQuery } from '@/api/common';

import { formatDateTime } from '@mud/foundation';

import { documentStageOf } from '../../utils/helpers';

type Translate = (key: string, params?: Record<string, unknown>) => string;

/** 阶段 → 后端筛选参数（单一维度，避免三个下拉语义重叠） */
export function stageParams(stage?: string): Partial<PageQuery> & {
  onlyFailed?: boolean;
  status?: AiKnowledgeDocument['status'];
} {
  switch (stage) {
    case 'cancelled': {
      return { status: 'Cancelled' };
    }
    case 'failed': {
      return { status: 'Failed' };
    }
    case 'onlyFailed': {
      return { onlyFailed: true };
    }
    case 'pending': {
      return { status: 'Pending' };
    }
    case 'processing': {
      return { status: 'Processing' };
    }
    case 'ready': {
      return { status: 'Ready' };
    }
    default: {
      return {};
    }
  }
}

/**
 * 展示函数集合：全部为纯函数（t 作为入参），供表格单元格与空态复用。
 * 只依赖 helpers 与 formatDateTime，不持有列表状态。
 */
export function createDocumentPresenters(t: Translate) {
  /** 页码清单按中文顿号展示（后端以逗号分隔） */
  function pageListText(pages?: null | string) {
    return (pages ?? '').split(',').filter(Boolean).join('、');
  }

  /** 解析档位展示名：缺省按库级默认（Enhanced）渲染，避免旧数据留空时显示空白 */
  function ocrModeLabel(mode?: null | string) {
    if (mode === 'Vision') {
      return t('pages.ai.knowledge.ocrModeVision');
    }
    return mode === 'Basic'
      ? t('pages.ai.knowledge.ocrModeBasic')
      : t('pages.ai.knowledge.ocrModeEnhanced');
  }

  function formatTime(value?: null | string) {
    return formatDateTime(value ?? undefined) || '-';
  }

  /** 索引时间拆成「日期 / 时刻」两行，窄列也能完整展示 */
  function dateTimeParts(value?: null | string) {
    const [date, time] = formatTime(value).split(' ');
    return { date, time: time ?? '' };
  }

  /** 文档错误文案：解析失败与向量同步失败共用一个展示位 */
  function documentError(document: AiKnowledgeDocument) {
    return document.lastError || document.vectorSyncError || '';
  }

  /**
   * 文件名悬停补充信息。
   * 表格开启 `showOverflow` 后行高固定，文件列只能容纳「文件名 + 一行副信息」，
   * 增强说明与元数据这类长文本统一收进悬停提示，避免第三行被行底裁掉。
   */
  function fileNameTip(document: AiKnowledgeDocument) {
    return [
      document.fileName,
      `${document.code} · ${t('pages.ai.knowledge.generationLabel', {
        generation: document.indexGeneration,
      })}`,
      document.enhanceNote,
      document.metaFieldsJson
        ? t('pages.ai.knowledge.metaFieldsLabel', {
            fields: document.metaFieldsJson,
          })
        : '',
    ]
      .filter(Boolean)
      .join('\n');
  }

  function stageOf(document: AiKnowledgeDocument) {
    return documentStageOf(
      document.status,
      document.vectorSyncStatus,
      document.cancelRequested,
    );
  }

  function stageLabel(document: AiKnowledgeDocument) {
    return t(`pages.ai.knowledge.${stageOf(document).key}`);
  }

  /** 进度条只在索引推进期展示：处理中（未请求取消）或本地就绪但向量仍在同步 */
  function showStageProgress(document: AiKnowledgeDocument) {
    if (document.status === 'Processing') {
      return !document.cancelRequested;
    }
    return (
      document.status === 'Ready' && document.vectorSyncStatus === 'Syncing'
    );
  }

  /** 取消入口：待处理/处理中且尚未请求取消（处理中已打标即「取消中」，不再重复提供） */
  function canStartCancel(document: AiKnowledgeDocument) {
    return (
      !document.cancelRequested &&
      (document.status === 'Pending' || document.status === 'Processing')
    );
  }

  return {
    canStartCancel,
    dateTimeParts,
    documentError,
    fileNameTip,
    formatTime,
    ocrModeLabel,
    pageListText,
    showStageProgress,
    stageLabel,
    stageOf,
  };
}

export type DocumentPresenters = ReturnType<typeof createDocumentPresenters>;
