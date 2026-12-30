import type { AiKnowledgeDocument } from '@/api/ai/knowledge/model';
import type { ID } from '@/api/common';

import type {
  ComponentPublicInstance,
  InjectionKey,
  UnwrapNestedRefs,
} from 'vue';

import type { DocumentPresenters } from '../utils/document-presenters';
import type { DocumentBatchActions } from './use-document-batch-actions';
import type { DocumentQueryResult } from './use-document-query';
import type { DocumentRowActions } from './use-document-row-actions';

import { inject } from 'vue';

/** 面板同树上下文：壳装配权限/查询/动作，表格分区只消费不重复实现 */
export interface DocumentsPanelContext {
  /** 表格实例回填：上下文经 reactive 包裹，ref 读取会被解包，模板 ref 只能走回调写入 */
  bindTable: (instance: ComponentPublicInstance | Element | null) => void;
  /** 经 reactive 注入后嵌套 ref 会被解包，消费方按普通值读取 */
  batch: UnwrapNestedRefs<DocumentBatchActions>;
  canExportDocuments: boolean;
  canImportFromCenter: boolean;
  canRead: boolean;
  canRemoveDocument: boolean;
  canReprocess: boolean;
  canUpload: boolean;
  chunksDocumentId: ID | null;
  chunksFileName: string;
  chunksOpen: boolean;
  clearFilter: () => void;
  exportingDocuments: boolean;
  filtersActive: boolean;
  gridOptions: DocumentQueryResult['gridOptions'];
  handleExportDocuments: () => void;
  handlePageChange: () => void;
  handleSelectionChange: (payload: { records: AiKnowledgeDocument[] }) => void;
  importDisabledReason: string;
  knowledgeEnabled: boolean;
  /** 文档查看抽屉：行级原文能力位随目标一起打开，避免再向抽屉传权限快照 */
  openChunks: (document: {
    canDownloadOriginal?: boolean;
    fileName: string;
    id: ID;
    status: AiKnowledgeDocument['status'];
  }) => void;
  /** 人工切块边界录入（manual 预设） */
  openManualBoundaries: (document: {
    fileName: string;
    id: ID;
    manualBoundariesJson?: null | string;
  }) => void;
  /** OCR 人工校对抽屉：低置信标签可带起始页直接定位 */
  openProofread: (
    document: { fileName: string; id: ID },
    initialPage?: number,
  ) => void;
  openPicker: () => void;
  openUploadModal: () => void;
  pickerOpen: boolean;
  presenters: DocumentPresenters;
  rowActions: DocumentRowActions;
  selectedRows: AiKnowledgeDocument[];
  uploadActiveCount: number;
  uploadDisabled: boolean;
  uploadDisabledReason: string;
  uploadOpen: boolean;
}

export const DOCUMENTS_PANEL_KEY: InjectionKey<DocumentsPanelContext> = Symbol(
  'mud-admin-documents-panel',
);

/** 表格分区取上下文：缺失即挂载点错误，直接失败而不是渲染空表格 */
export function useDocumentsPanelContext(): DocumentsPanelContext {
  const context = inject(DOCUMENTS_PANEL_KEY);
  if (!context) {
    throw new Error('missing ai knowledge documents panel context');
  }
  return context;
}
