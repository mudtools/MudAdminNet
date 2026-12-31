import type { DocumentCategory, DocumentShare } from '@mud/contracts/document';

import { describe, expect, it } from 'vitest';

import {
  buildCategoryTree,
  categorySelectOptions,
  excludeCategorySubtree,
  flattenCategories,
  uniqueStrings,
} from '../category-tree';
import {
  documentDownloadName,
  documentPreviewHeaderInfo,
  extractDocumentSuffix,
  formatFileSize,
  normalizeDocumentSuffix,
} from '../file-meta';
import { getShareState, maskShareCode } from '../share';

function category(
  id: string,
  parentId: string,
  name: string,
  sort = 1,
): DocumentCategory {
  return {
    code: id,
    id,
    isSystem: false,
    name,
    parentId,
    sort,
    version: 1,
  };
}

describe('文档分类树', () => {
  it('按父子关系构建并排序，未知父节点作为根', () => {
    const tree = buildCategoryTree([
      category('2', '1', '子 B', 2),
      category('1', '0', '根', 1),
      category('3', '1', '子 A', 1),
      category('4', '999', '孤儿', 1),
    ]);

    expect(tree.map((node) => node.id)).toEqual(['1', '4']);
    expect(tree[0]?.children?.map((node) => node.id)).toEqual(['3', '2']);
    expect(flattenCategories(tree).map((node) => node.id)).toEqual([
      '1',
      '3',
      '2',
      '4',
    ]);
  });

  it('排除自身及整棵子树，并生成级联选项', () => {
    const tree = buildCategoryTree([
      category('1', '0', '根'),
      category('2', '1', '子'),
      category('3', '2', '孙'),
    ]);

    expect(
      flattenCategories(excludeCategorySubtree(tree, '2')).map(
        (node) => node.id,
      ),
    ).toEqual(['1']);
    expect(categorySelectOptions(tree)[0]?.children?.[0]?.label).toBe('子');
  });

  it('去重并剔除空值', () => {
    expect(uniqueStrings([1, '1', null, undefined, '', '2'])).toEqual([
      '1',
      '2',
    ]);
  });
});

describe('文件展示辅助', () => {
  it('体积格式化与预览标题摘要', () => {
    expect(formatFileSize(0)).toBe('0 B');
    expect(formatFileSize(1024)).toBe('1.0 KB');
    expect(formatFileSize(10 * 1024)).toBe('10 KB');
    expect(formatFileSize('invalid')).toBe('0 B');
    expect(documentPreviewHeaderInfo('a.xlsx', 'xlsx', '1024')).toEqual({
      fileName: 'a.xlsx',
      meta: 'xlsx · 1.0 KB',
    });
    expect(documentPreviewHeaderInfo('a')).toEqual({
      fileName: 'a',
      meta: '未知类型',
    });
  });

  it('后缀提取与下载名补全的边界值', () => {
    expect(extractDocumentSuffix('a.PDF')).toBe('pdf');
    expect(extractDocumentSuffix('README')).toBe('');
    expect(extractDocumentSuffix('a.pdf', '   ')).toBe('pdf');
    expect(extractDocumentSuffix('a.pdf', ' .XLSX ')).toBe('xlsx');
    expect(normalizeDocumentSuffix('a.markdown')).toBe('md');
    expect(normalizeDocumentSuffix('pdf')).toBe('');
    expect(documentDownloadName('报告', '')).toBe('报告');
    expect(documentDownloadName('报告', 'xlsx')).toBe('报告.xlsx');
    expect(documentDownloadName('报告.XLSX', 'xlsx')).toBe('报告.XLSX');
    expect(documentDownloadName('report', '.pdf')).toBe('report.pdf');
  });
});

describe('分享状态', () => {
  function share(overrides: Partial<DocumentShare> = {}): DocumentShare {
    return {
      categoryId: '1',
      documentId: '1',
      documentName: 'a',
      expireTime: new Date(Date.now() + 60_000).toISOString(),
      hasPassword: false,
      id: '1',
      isCancelled: false,
      isExhausted: false,
      isExpired: false,
      shareCode: 'abcdefghijk',
      version: 1,
      visitCount: '0',
      ...overrides,
    };
  }

  it('取消优先于过期，其次次数耗尽', () => {
    expect(getShareState(share({ isCancelled: true }))).toBe('Cancelled');
    expect(getShareState(share({ isExpired: true }))).toBe('Expired');
    expect(getShareState(share({ maxVisit: '1', visitCount: '1' }))).toBe(
      'LimitReached',
    );
    expect(getShareState(share())).toBe('Active');
  });

  it('分享码脱敏', () => {
    expect(maskShareCode('short')).toBe('****');
    expect(maskShareCode('abcdefghijk')).toBe('abcd****hijk');
  });
});
