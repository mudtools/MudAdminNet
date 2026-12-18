import type { DocumentItem } from '@/api/document/model';

import { computed } from 'vue';

import { message, Modal } from 'antdv-next';
import { beforeEach, describe, expect, it, vi } from 'vitest';

import { useDocumentBatchActions } from '../use-document-batch-actions';

const api = vi.hoisted(() => ({
  documentBatchDownload: vi.fn(),
  documentRemove: vi.fn(),
}));

vi.mock('@/api/document', () => api);
vi.mock('@/utils/download', () => ({ downloadFileFromBlob: vi.fn() }));
vi.mock('@/views/document/shared', () => ({
  errorMessage: (error: unknown, fallback: string) =>
    error instanceof Error && error.message ? error.message : fallback,
  formatFileSize: (value: number) => String(value),
}));
vi.mock('@antdv-next/icons', () => ({
  DeleteOutlined: { name: 'DeleteOutlined' },
  DownloadOutlined: { name: 'DownloadOutlined' },
  ShareAltOutlined: { name: 'ShareAltOutlined' },
  SwapOutlined: { name: 'SwapOutlined' },
}));
vi.mock('antdv-next', () => ({
  message: { error: vi.fn(), success: vi.fn(), warning: vi.fn() },
  Modal: { confirm: vi.fn() },
}));

const t = (key: string) => key;

function makeRow(id: string): DocumentItem {
  return {
    categoryId: '1',
    code: `DOC-${id}`,
    contentType: 'application/pdf',
    createTime: '2026-01-01T00:00:00Z',
    fileSize: '10',
    fileSuffix: 'pdf',
    id,
    knowledgeImports: [],
    name: `文档${id}`,
    ownerId: 'user-1',
    status: 'Published',
    tagIds: [],
    tags: [],
    version: 1,
  } as DocumentItem;
}

describe('文档批量操作', () => {
  const rows = [makeRow('1'), makeRow('2')];

  function createBatch(overrides: Record<string, unknown> = {}) {
    const selectedKeys = computed(() => ['1', '2']);
    const hasSelection = computed(() => true);
    const ensureBatchWithinLimit = vi.fn(() => true);
    const getSelectedRows = vi.fn(() => rows);
    const clearSelection = vi.fn();
    const openMove = vi.fn();
    const openShare = vi.fn();
    const refresh = vi.fn(async () => {});

    const batch = useDocumentBatchActions({
      canDownload: true,
      canEdit: true,
      canRemove: true,
      canShare: true,
      clearSelection,
      ensureBatchWithinLimit,
      getSelectedRows,
      hasSelection,
      openMove,
      openShare,
      refresh,
      selectedKeys,
      t,
      ...overrides,
    });

    return {
      batch,
      clearSelection,
      ensureBatchWithinLimit,
      getSelectedRows,
      openMove,
      openShare,
      refresh,
      selectedKeys,
    };
  }

  beforeEach(() => {
    vi.clearAllMocks();
    api.documentBatchDownload.mockResolvedValue(new Blob());
    api.documentRemove.mockResolvedValue(undefined);
  });

  it('菜单项按权限与选中态计算可用性', () => {
    const { batch } = createBatch({ canRemove: false });
    const items = batch.batchMenuItems.value ?? [];
    const disabledByKey = Object.fromEntries(
      items.map((item) => [
        item?.key,
        Boolean((item as undefined | { disabled?: boolean })?.disabled),
      ]),
    );
    expect(disabledByKey.remove).toBe(true);
    expect(disabledByKey.download).toBe(false);
    expect(items.map((item) => item?.key)).toEqual([
      'remove',
      'download',
      'share',
      'move',
    ]);
  });

  it('未选中时全部禁用', () => {
    const { batch } = createBatch({ hasSelection: computed(() => false) });
    const disabled = batch.batchActionDisabled.value;
    expect(disabled).toEqual({
      download: true,
      move: true,
      remove: true,
      share: true,
    });
  });

  it('批量删除走确认后调用接口并刷新', async () => {
    const { batch, clearSelection, refresh } = createBatch();
    (Modal.confirm as ReturnType<typeof vi.fn>).mockImplementation(
      (options: any) => options.onOk?.(),
    );

    batch.handleBatchAction('remove');
    await Promise.resolve();

    expect(api.documentRemove).toHaveBeenCalledWith(['1', '2']);
    expect(message.success).toHaveBeenCalledWith(
      'pages.document.list.batchRemoveSuccess',
    );
    expect(clearSelection).toHaveBeenCalled();
    expect(refresh).toHaveBeenCalled();
  });

  it('批量下载超限被拦截且不发请求', () => {
    const { batch } = createBatch({
      ensureBatchWithinLimit: vi.fn(() => false),
    });

    batch.handleBatchAction('download');

    expect(api.documentBatchDownload).not.toHaveBeenCalled();
  });

  it('批量下载在限额内调用接口', async () => {
    const { batch } = createBatch();
    batch.handleBatchAction('download');
    await Promise.resolve();
    await Promise.resolve();

    expect(api.documentBatchDownload).toHaveBeenCalledWith(['1', '2']);
  });

  it('批量分享与转移透传选中行/键', () => {
    const { batch, getSelectedRows, openMove, openShare } = createBatch();

    batch.handleBatchAction('share');
    expect(getSelectedRows).toHaveBeenCalled();
    expect(openShare).toHaveBeenCalledWith(rows);

    batch.handleBatchAction('move');
    expect(openMove).toHaveBeenCalledWith(['1', '2']);
  });
});
