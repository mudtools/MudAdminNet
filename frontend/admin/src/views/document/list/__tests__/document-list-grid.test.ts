import type { DocumentItem } from '@/api/document/model';

import type { Ref } from 'vue';

import { ref } from 'vue';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import { createDocumentListGridOptions } from '../document-list-grid';

vi.mock('@/api/document', () => ({ documentList: vi.fn() }));
vi.mock('@/components/vxe-table', () => ({
  resolveQueryFormValues: vi.fn(),
  useTableQuery: vi.fn(),
  withDefaultVxeGridOptions: (options: Record<string, unknown>) => options,
}));

function makeRow(overrides: Partial<DocumentItem> = {}): DocumentItem {
  return {
    categoryId: '1',
    code: 'DOC-1',
    contentType: 'application/pdf',
    createTime: '2026-01-01T00:00:00Z',
    fileSize: '1024',
    fileSuffix: 'pdf',
    id: '9007199254740993',
    knowledgeImports: [],
    name: '文档一',
    ownerId: 'user-1',
    status: 'Published',
    tagIds: [],
    tags: [],
    version: 1,
    ...overrides,
  } as DocumentItem;
}

describe('文档列表表格勾选配置', () => {
  let source: {
    searchFormRef: Ref<undefined>;
    syncChecked: ReturnType<typeof vi.fn>;
    tableLoading: Ref<boolean>;
  };

  beforeEach(() => {
    source = {
      searchFormRef: ref(undefined),
      syncChecked: vi.fn(),
      tableLoading: ref(false),
    };
  });

  function checkMethod(row: DocumentItem) {
    const options = createDocumentListGridOptions(source as any);
    return options.checkboxConfig?.checkMethod?.({ row } as any);
  }

  it('缺少任一批量动作的行禁用勾选', () => {
    expect(checkMethod(makeRow())).toBe(true);
    expect(checkMethod(makeRow({ allowedActions: ['view'] }))).toBe(false);
    expect(checkMethod(makeRow({ allowedActions: ['download'] }))).toBe(true);
  });

  it('allowedActions 缺失时按后端回退放行', () => {
    const row = makeRow();
    delete row.allowedActions;
    expect(checkMethod(row)).toBe(true);
  });
});
