import type { DocumentPresenters } from '../utils/document-presenters';

import { flushPromises } from '@vue/test-utils';
import { ref } from 'vue';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import { useDocumentBatchActions } from '../composables/use-document-batch-actions';
import { useDocumentRowActions } from '../composables/use-document-row-actions';
import { createDocumentPresenters } from '../utils/document-presenters';

const state = vi.hoisted(() => ({
  confirm: null as null | Record<string, any>,
  message: {
    error: vi.fn(),
    info: vi.fn(),
    success: vi.fn(),
  },
  modal: {
    warning: vi.fn(),
  },
}));

const api = vi.hoisted(() => ({
  aiKnowledgeBatchRemove: vi.fn(),
  aiKnowledgeBatchReprocess: vi.fn(),
  aiKnowledgeCancelIndex: vi.fn(),
  aiKnowledgeDownload: vi.fn(),
  aiKnowledgeRemoveDocument: vi.fn(),
  aiKnowledgeReprocess: vi.fn(),
}));
vi.mock('@/api/ai/knowledge', () => api);

vi.mock('@/utils/download', () => ({ downloadFileFromBlob: vi.fn() }));

vi.mock('@mud/ui/locales', () => ({
  useMudI18n: () => ({
    t: (key: string, params?: Record<string, unknown>) =>
      params ? `${key}:${JSON.stringify(params)}` : key,
  }),
}));

vi.mock('@antdv-next/icons', () => {
  const icon = { name: 'Icon' };
  return {
    DeleteOutlined: icon,
    DownloadOutlined: icon,
    ProfileOutlined: icon,
    StopOutlined: icon,
    SyncOutlined: icon,
    ThunderboltOutlined: icon,
  };
});

vi.mock('antdv-next', () => ({
  message: state.message,
  Modal: {
    confirm: vi.fn((options: Record<string, any>) => {
      state.confirm = options;
    }),
    warning: state.modal.warning,
  },
}));

const t = (key: string, params?: Record<string, unknown>) =>
  params ? `${key}:${JSON.stringify(params)}` : key;

function row(overrides: Record<string, unknown> = {}) {
  return {
    id: 'doc-1',
    fileName: '制度.pdf',
    status: 'Ready',
    vectorSyncStatus: 'Synced',
    canDownloadOriginal: true,
    cancelRequested: false,
    ...overrides,
  } as never;
}

function presenters(): DocumentPresenters {
  return createDocumentPresenters(t);
}

beforeEach(() => {
  vi.clearAllMocks();
  state.confirm = null;
});

describe('文档行操作', () => {
  function actions(overrides: Record<string, unknown> = {}) {
    const deps = {
      canRead: () => true,
      canRemoveDocument: () => true,
      canReprocess: () => true,
      knowledgeId: ref('77'),
      manualBoundariesAvailable: ref(true),
      onChanged: vi.fn(),
      openManualBoundaries: vi.fn(),
      presenters: presenters(),
      refresh: vi.fn(),
      ...overrides,
    };
    return { deps, ...useDocumentRowActions(deps) };
  }

  it('下载权限或文件不可下载时不出现下载项', () => {
    const { rowActionItems } = actions({ canRead: () => false });
    expect(rowActionItems(row()).map((item) => item?.key)).not.toContain(
      'download',
    );
  });

  it('就绪文档给出四个重跑档位，待处理文档给出取消', () => {
    const { rowActionItems } = actions();
    expect(rowActionItems(row()).map((item) => item?.key)).toEqual([
      'download',
      'manualBoundaries',
      'reprocess',
      'basicReprocess',
      'enhancedReprocess',
      'visionReprocess',
      'remove',
    ]);
    expect(
      rowActionItems(row({ status: 'Pending' })).map((item) => item?.key),
    ).toEqual(['cancel', 'remove']);
  });

  it('非 manual 生效态不出现人工边界入口', () => {
    const { rowActionItems } = actions({
      manualBoundariesAvailable: ref(false),
    });
    expect(rowActionItems(row()).map((item) => item?.key)).not.toContain(
      'manualBoundaries',
    );
  });

  it('更多里的重新索引先确认再调用并按档位提示', async () => {
    const onChanged = vi.fn();
    const refresh = vi.fn();
    const { handleRowAction } = actions({ onChanged, refresh });

    handleRowAction('visionReprocess', row());
    expect(state.confirm?.title).toContain('visionReprocessConfirm');
    await state.confirm?.onOk();
    await flushPromises();

    expect(api.aiKnowledgeReprocess).toHaveBeenCalledWith(
      '77',
      'doc-1',
      'Vision',
      true,
    );
    expect(state.message.success).toHaveBeenCalledWith(
      expect.stringContaining('visionReprocessSubmitted'),
    );
    expect(refresh).toHaveBeenCalled();
    expect(onChanged).toHaveBeenCalled();
  });

  it('下载失败时透传后端错误文案', async () => {
    api.aiKnowledgeDownload.mockRejectedValueOnce(new Error('下载受限'));
    const { handleRowAction } = actions();

    handleRowAction('download', row());
    await flushPromises();

    expect(state.message.error).toHaveBeenCalledWith('下载受限');
  });
});

describe('文档批量操作', () => {
  function actions(selected: ReturnType<typeof row>[]) {
    const deps = {
      knowledgeId: ref('77'),
      onChanged: vi.fn(),
      refresh: vi.fn(),
      reload: vi.fn(),
      selectedRows: ref(selected),
    };
    return { deps, ...useDocumentBatchActions(deps) };
  }

  it('只对可召回行下发重索引，忽略项提示', async () => {
    api.aiKnowledgeBatchReprocess.mockResolvedValueOnce({
      failures: [],
      succeeded: 1,
    });
    const { handleBatchReprocess, reprocessables } = actions([
      row({ id: 'ready' }),
      row({ id: 'processing', status: 'Processing' }),
    ]);

    expect(reprocessables.value.map((item) => item.id)).toEqual(['ready']);

    handleBatchReprocess();
    expect(state.message.info).toHaveBeenCalledWith(
      expect.stringContaining('batchIgnored'),
    );

    await state.confirm?.onOk();
    await flushPromises();

    expect(api.aiKnowledgeBatchReprocess).toHaveBeenCalledWith('77', ['ready']);
    expect(state.message.success).toHaveBeenCalledWith(
      expect.stringContaining('batchResult'),
    );
  });

  it('存在失败明细时用警告弹窗分号汇总', async () => {
    api.aiKnowledgeBatchReprocess.mockResolvedValueOnce({
      failed: 1,
      failures: [{ documentId: 'ready', reason: '向量服务异常' }],
      succeeded: 0,
    });
    const { handleBatchReprocess } = actions([row({ id: 'ready' })]);

    handleBatchReprocess();
    await state.confirm?.onOk();
    await flushPromises();

    expect(state.modal.warning).toHaveBeenCalledWith(
      expect.objectContaining({
        content: 'ready：向量服务异常',
      }),
    );
  });

  it('未勾选时不弹删除确认', () => {
    const { handleBatchRemove } = actions([]);
    handleBatchRemove();
    expect(state.confirm).toBeNull();
  });

  it('批量删除确认后调用接口并重置列表', async () => {
    const { deps, handleBatchRemove } = actions([row({ id: 'doc-1' })]);
    api.aiKnowledgeBatchRemove.mockResolvedValueOnce({
      failures: [],
      succeeded: 1,
    });

    handleBatchRemove();
    expect(state.confirm?.content).toContain('batchRemoveConfirm');
    await state.confirm?.onOk();
    await flushPromises();

    expect(api.aiKnowledgeBatchRemove).toHaveBeenCalledWith('77', ['doc-1']);
    expect(deps.reload).toHaveBeenCalled();
    expect(deps.onChanged).toHaveBeenCalled();
  });
});
