import type { DocumentItem } from '@/api/document/model';
import type { VxeGridInstance } from 'vxe-table';

import { documentPolicy } from '@/api/document';
import { message } from 'antdv-next';
import { beforeEach, describe, expect, it, vi } from 'vitest';

import { useDocumentSelection } from '../use-document-selection';

const t = (key: string) => key;

vi.mock('@/api/document', () => ({ documentPolicy: vi.fn() }));

function makeRow(id: string, fileSize = '10'): DocumentItem {
  return {
    categoryId: '1',
    code: `DOC-${id}`,
    contentType: 'application/pdf',
    createTime: '2026-01-01T00:00:00Z',
    fileSize,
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

describe('文档选择态', () => {
  let cardRows: DocumentItem[];
  let table: VxeGridInstance<DocumentItem>;

  beforeEach(() => {
    cardRows = [makeRow('1'), makeRow('2')];
    table = {
      clearCheckboxReserve: vi.fn(),
      clearCheckboxRow: vi.fn(),
      getData: () => cardRows,
      setCheckboxRow: vi.fn(),
    } as unknown as VxeGridInstance<DocumentItem>;
    vi.restoreAllMocks();
    vi.mocked(documentPolicy).mockResolvedValue({
      batchDownloadMaxBytes: '100',
      batchOperationMaxCount: 2,
    } as Awaited<ReturnType<typeof documentPolicy>>);
  });

  function createSelection() {
    return useDocumentSelection({
      getCardRows: () => cardRows,
      getTable: () => table,
      t,
    });
  }

  it('选中集合跨页保留，键统一为字符串', () => {
    const { selectedKeys, getSelectedRows, selectedMap, setSelected } =
      createSelection();

    setSelected(makeRow('1'), true);
    setSelected(makeRow('2', '60'), true);
    expect(selectedKeys.value).toEqual(['1', '2']);
    expect(getSelectedRows()).toHaveLength(2);

    // 模拟翻页：原页面行不在卡片数据中，选中集合仍保留
    cardRows = [];
    expect(selectedMap.value.size).toBe(2);
  });

  it('卡片勾选按当前页数据反查行对象', () => {
    const { setCardSelected, selectedKeys, getSelectedRows } =
      createSelection();

    setCardSelected('2', true);
    expect(selectedKeys.value).toEqual(['2']);
    expect(getSelectedRows()[0]?.name).toBe('文档2');

    setCardSelected('2', false);
    expect(selectedKeys.value).toEqual([]);
  });

  it('表格查询回填勾选状态，清空时同步清掉表格勾选与保留', () => {
    const { setSelected, syncCheckboxFromSelection, clearSelection } =
      createSelection();
    setSelected(cardRows[0] ?? makeRow('1'), true);

    syncCheckboxFromSelection();
    expect(table.setCheckboxRow).toHaveBeenCalledWith(
      cardRows[1] ?? makeRow('2'),
      false,
    );

    clearSelection();
    expect(table.clearCheckboxRow).toHaveBeenCalled();
    expect(table.clearCheckboxReserve).toHaveBeenCalled();
  });

  it('超过批量上限时提示并拒绝', async () => {
    const selection = createSelection();
    await selection.loadPolicy();
    const { setSelected, ensureBatchWithinLimit } = selection;
    setSelected(cardRows[0] ?? makeRow('1'), true);
    setSelected(cardRows[1] ?? makeRow('2'), true);
    setSelected(makeRow('3'), true);

    const warning = vi.spyOn(message, 'warning');
    expect(ensureBatchWithinLimit()).toBe(false);
    expect(warning).toHaveBeenCalledWith(
      'pages.document.list.batchLimitExceeded',
    );
  });

  it('批量下载体积校验仅在 download 模式生效', async () => {
    const selection = createSelection();
    await selection.loadPolicy();
    const { setSelected, ensureBatchWithinLimit } = selection;
    setSelected(makeRow('1', '60'), true);
    setSelected(makeRow('2', '60'), true);

    const warning = vi.spyOn(message, 'warning');
    expect(ensureBatchWithinLimit()).toBe(true);
    expect(warning).not.toHaveBeenCalled();

    expect(ensureBatchWithinLimit('download')).toBe(false);
    expect(warning).toHaveBeenCalledWith(
      'pages.document.list.batchDownloadSizeExceeded',
    );
  });

  it('策略未下发体积上限时跳过校验', async () => {
    vi.mocked(documentPolicy).mockResolvedValue({
      batchDownloadMaxBytes: undefined,
      batchOperationMaxCount: 50,
    } as unknown as Awaited<ReturnType<typeof documentPolicy>>);
    const selection = createSelection();
    await selection.loadPolicy();
    const { setSelected, ensureBatchWithinLimit } = selection;
    setSelected(makeRow('1', '60'), true);
    setSelected(makeRow('2', '60'), true);

    expect(ensureBatchWithinLimit('download')).toBe(true);
  });

  it('策略加载失败时回退到默认上限', async () => {
    vi.mocked(documentPolicy).mockRejectedValue(new Error('network'));
    const selection = createSelection();
    await selection.loadPolicy();
    const { setSelected, ensureBatchWithinLimit } = selection;
    setSelected(cardRows[0] ?? makeRow('1'), true);

    expect(ensureBatchWithinLimit()).toBe(true);
  });

  it('表格全选事件按当前页行批量写入选中集合', () => {
    const selection = createSelection();
    selection.gridEvents.checkboxChange?.({
      checked: true,
      row: cardRows[0],
    } as never);
    expect(selection.selectedKeys.value).toEqual(['1']);
  });
});
