import type { DocumentItem } from '@/api/document/model';

import type { DocumentPermissionFlags } from '../document-list-model';

import { describe, expect, it } from 'vitest';

import {
  buildDocumentQuery,
  createDocumentPermissions,
  documentStatusLabel,
  getRowActionItems,
  isAllowed,
  KNOWLEDGE_STATUS_META,
  knowledgeStatusLabel,
} from '../document-list-model';

const t = (key: string) => key;

function makeRecord(overrides: Partial<DocumentItem> = {}): DocumentItem {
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

describe('文档列表模型', () => {
  it('权限标志集中计算', () => {
    const granted = new Set([
      'document:document:download',
      'document:document:share',
      'document:list',
    ]);
    const flags = createDocumentPermissions((codes) =>
      codes.some((code) => granted.has(code)),
    );
    expect(flags.canList).toBe(true);
    expect(flags.canDownload).toBe(true);
    expect(flags.canShare).toBe(true);
    expect(flags.canEdit).toBe(false);
    expect(flags.canUpload).toBe(false);
  });

  it('查询参数：去空白、空值不下发、ALL 视为未选分类', () => {
    const query = buildDocumentQuery(
      {
        categoryId: 'ALL',
        keyword: '  合同  ',
        status: 'Draft',
        tagIds: [],
      },
      { pageNum: 2, pageSize: 20 },
    );
    expect(query).toEqual({
      categoryId: undefined,
      keyword: '合同',
      pageNum: 2,
      pageSize: 20,
      status: 'Draft',
      tagIds: undefined,
    });
  });

  it('allowedActions 缺失回退放行，显式缺失动作才拦截', () => {
    expect(isAllowed(makeRecord(), 'edit')).toBe(true);
    expect(
      isAllowed(makeRecord({ allowedActions: ['view'] }), 'download'),
    ).toBe(false);
    expect(isAllowed(makeRecord({ allowedActions: ['view'] }), 'view')).toBe(
      true,
    );
  });

  it('行内更多菜单按权限与后端动作集合生成', () => {
    const record = makeRecord({ status: 'Draft' });
    const allFlags: DocumentPermissionFlags = {
      canAddCategory: true,
      canArchive: true,
      canDownload: true,
      canEdit: true,
      canList: true,
      canPreview: true,
      canPublish: true,
      canRemove: true,
      canSetPermission: true,
      canShare: true,
      canUpload: true,
    };

    expect(
      getRowActionItems(record, allFlags, t).map((item) => item?.key),
    ).toEqual(['status', 'share', 'permission', 'knowledge', 'remove']);

    const restricted = getRowActionItems(
      makeRecord({ allowedActions: ['view'] }),
      allFlags,
      t,
    );
    expect(restricted).toEqual([]);

    const publishedWithoutArchive = getRowActionItems(
      makeRecord({ status: 'Published', allowedActions: ['archive'] }),
      { ...allFlags, canArchive: false },
      t,
    );
    expect(publishedWithoutArchive.map((item) => item?.key)).not.toContain(
      'status',
    );
  });

  it('知识库与文档状态标签映射', () => {
    expect(KNOWLEDGE_STATUS_META.Ready?.color).toBe('success');
    expect(knowledgeStatusLabel('Ready', t)).toBe(
      'pages.document.list.knowledgeReady',
    );
    expect(knowledgeStatusLabel('Unknown', t)).toBe('Unknown');
    expect(documentStatusLabel('Archived', t)).toBe(
      'pages.document.list.statusArchived',
    );
  });
});
