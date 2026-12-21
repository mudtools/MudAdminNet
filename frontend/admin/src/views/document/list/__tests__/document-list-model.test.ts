import type { DocumentItem } from '@/api/document/model';

import type { DocumentPermissionFlags } from '../document-list-model';

import { describe, expect, it } from 'vitest';

import {
  BATCH_ROW_ACTION,
  buildDocumentQuery,
  canBatchSelect,
  createDocumentActions,
  createDocumentPermissions,
  getRowActionItems,
  isAllowed,
  PRIMARY_ACTION_KEYS,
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
  it('动作模型：全权限已发布文档产出完整动作序列', () => {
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
      createDocumentActions(
        makeRecord({ status: 'Published' }),
        allFlags,
        t,
      ).map((item) => item.key),
    ).toEqual([
      'preview',
      'download',
      'edit',
      'status',
      'share',
      'permission',
      'knowledge',
      'remove',
    ]);
  });

  it('动作模型：表格主操作与更多菜单拼回完整集合（单一来源）', () => {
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
    const record = makeRecord({ status: 'Draft' });
    const full = createDocumentActions(record, allFlags, t);
    const primary = full.filter((item) =>
      (PRIMARY_ACTION_KEYS as readonly string[]).includes(item.key),
    );
    const more = getRowActionItems(record, allFlags, t);

    expect(primary.map((item) => item.key)).toEqual([
      'preview',
      'download',
      'edit',
    ]);
    expect(more.map((item) => item?.key)).toEqual(
      full
        .filter(
          (item) =>
            !(PRIMARY_ACTION_KEYS as readonly string[]).includes(item.key),
        )
        .map((item) => item.key),
    );
  });

  it('动作模型：allowedActions 与功能权限同时缺失时不产出动作', () => {
    const restrictedFlags: DocumentPermissionFlags = {
      canAddCategory: false,
      canArchive: false,
      canDownload: false,
      canEdit: false,
      canList: true,
      canPreview: false,
      canPublish: false,
      canRemove: false,
      canSetPermission: false,
      canShare: false,
      canUpload: false,
    };

    expect(
      createDocumentActions(
        makeRecord({ allowedActions: ['view'] }),
        restrictedFlags,
        t,
      ),
    ).toEqual([]);
  });

  it('批量勾选资格：任一批量动作可用即可勾选，全不可用禁用', () => {
    expect(canBatchSelect(makeRecord())).toBe(true);
    expect(canBatchSelect(makeRecord({ allowedActions: ['view'] }))).toBe(
      false,
    );
    expect(canBatchSelect(makeRecord({ allowedActions: ['delete'] }))).toBe(
      true,
    );
    expect(BATCH_ROW_ACTION).toEqual({
      download: 'download',
      move: 'edit',
      remove: 'delete',
      share: 'share',
    });
  });
});
