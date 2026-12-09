import type {
  DocumentCategory,
  DocumentItem,
} from '@/api/document/model';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import {
  createDocumentSelectorSource,
  toDocumentSelectorItem,
} from '../sources/document';

const mocks = vi.hoisted(() => ({
  documentCategoryTree: vi.fn(),
  documentList: vi.fn(),
}));

vi.mock('@/api/document', () => ({
  documentCategoryTree: mocks.documentCategoryTree,
  documentList: mocks.documentList,
}));
vi.mock('@/components/access', () => ({
  useAccess: () => ({ hasAccessByCodes: () => true }),
}));

function row(overrides: Partial<DocumentItem> = {}): DocumentItem {
  return {
    allowedActions: ['edit', 'share', 'view'],
    categoryName: '制度',
    code: 'DOC-1',
    id: '1',
    name: '员工手册.pdf',
    ownerName: '张三',
    status: 'Published',
    ...overrides,
  } as DocumentItem;
}

beforeEach(() => {
  vi.clearAllMocks();
});

describe('文档选择器数据源', () => {
  it('无上下文时保留后端返回的文档状态', () => {
    const item = toDocumentSelectorItem(row());

    expect(item.key).toBe('1');
    expect(item.label).toBe('员工手册.pdf');
    expect(item.status).toBe('Published');
    expect(item.disabled).toBe(false);
    expect(item.raw).toMatchObject({ id: '1' });
  });

  it('缺少场景所需动作时置灰并打上权限标签', () => {
    const denied = toDocumentSelectorItem(row({ allowedActions: ['view'] }), {
      requiresAction: 'share',
    });
    expect(denied.status).toBe('noPermission');
    expect(denied.disabled).toBe(true);

    const allowed = toDocumentSelectorItem(
      row({ allowedActions: ['share', 'view'] }),
      { requiresAction: 'share' },
    );
    // 有权限时保留文档自身状态，交由调用方渲染真实状态标签
    expect(allowed.status).toBe('Published');
    expect(allowed.disabled).toBe(false);
  });

  it('目标知识库的合成状态优先于动作要求', () => {
    const imported = toDocumentSelectorItem(
      row({
        knowledgeImports: [
          {
            documentId: '1',
            knowledgeId: '9',
            knowledgeName: '知识库',
            status: 'Ready',
          },
        ],
      }),
      { knowledgeId: '9', requiresAction: 'edit' },
    );
    expect(imported.status).toBe('imported');
    expect(imported.disabled).toBe(true);

    const editable = toDocumentSelectorItem(
      row({ knowledgeImports: [], allowedActions: ['edit'] }),
      { knowledgeId: '9', requiresAction: 'edit' },
    );
    expect(editable.status).toBeUndefined();
    expect(editable.disabled).toBe(false);
  });

  it('分组树保留分类图标，缺失时用文件夹兜底', async () => {
    mocks.documentCategoryTree.mockResolvedValue([
      {
        children: [{ id: '2', icon: 'lucide:file-text', name: 'Word' }],
        icon: null,
        id: '1',
        name: '办公文档',
      },
    ] as unknown as DocumentCategory[]);

    const source = createDocumentSelectorSource();
    const groups = (await source.groups?.()) ?? [];

    expect(groups).toEqual([
      {
        children: [
          {
            children: undefined,
            icon: 'lucide:file-text',
            key: '2',
            label: 'Word',
          },
        ],
        icon: 'lucide:folder-open',
        key: '1',
        label: '办公文档',
      },
    ]);
  });

  it('不同上下文使用不同的缓存作用域，避免状态串味', () => {
    const plain = createDocumentSelectorSource();
    const share = createDocumentSelectorSource({ requiresAction: 'share' });
    const library = createDocumentSelectorSource({ knowledgeId: '9' });

    expect(new Set([library.id, plain.id, share.id]).size).toBe(3);
  });

  it('查询参数只在没有合成状态时下发状态筛选', async () => {
    mocks.documentList.mockResolvedValue({ rows: [row()], total: 1 });
    await createDocumentSelectorSource().search({
      keyword: '',
      pageNum: 2,
      pageSize: 20,
      status: 'Draft',
    });
    expect(mocks.documentList).toHaveBeenCalledWith(
      expect.objectContaining({ pageNum: 2, status: 'Draft' }),
    );

    mocks.documentList.mockClear();
    await createDocumentSelectorSource({ knowledgeId: '9' }).search({
      keyword: '',
      pageNum: 1,
      pageSize: 20,
      status: 'Draft',
    });
    expect(mocks.documentList).toHaveBeenCalledWith(
      expect.not.objectContaining({ status: 'Draft' }),
    );
  });
});
