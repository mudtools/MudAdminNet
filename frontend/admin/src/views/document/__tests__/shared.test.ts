import type { DocumentCategory, DocumentShare } from '@/api/document/model';

import { describe, expect, it } from 'vitest';

import {
  buildCategoryTree,
  categorySelectOptions,
  documentDownloadName,
  documentFileTypeMeta,
  documentPreviewHeaderInfo,
  documentStatusTag,
  excludeCategorySubtree,
  flattenCategories,
  formatFileSize,
  getShareState,
  maskShareCode,
  shareStatusMeta,
} from '../shared';

function category(
  id: string,
  parentId: string,
  sort: number,
  name = `分类${id}`,
): DocumentCategory {
  return {
    children: [],
    code: `CODE_${id}`,
    id,
    isSystem: false,
    name,
    parentId,
    sort,
    version: 1,
  };
}

function share(overrides: Partial<DocumentShare> = {}): DocumentShare {
  return {
    categoryId: '1',
    documentId: '10',
    documentName: '文档',
    expireTime: '2026-12-31T00:00:00Z',
    hasPassword: false,
    id: '1',
    isCancelled: false,
    isExhausted: false,
    isExpired: false,
    shareCode: 'abcdefghijklmnopqrstuv',
    version: 1,
    visitCount: '0',
    ...overrides,
  };
}

describe('文档分类树工具', () => {
  it('把扁平分类组装成按 sort 排序的多级树', () => {
    const tree = buildCategoryTree([
      category('2', '0', 2, '图片'),
      category('1', '0', 1, '办公文档'),
      category('3', '1', 1, 'Word'),
    ]);

    expect(tree.map((item) => item.id)).toEqual(['1', '2']);
    expect(tree[0]?.children?.map((item) => item.id)).toEqual(['3']);
  });

  it('展开后的选择项保留层级顺序', () => {
    const tree = buildCategoryTree([
      category('1', '0', 1, '办公文档'),
      category('3', '1', 1, 'Word'),
    ]);
    const flattened = flattenCategories(tree);
    const options = categorySelectOptions(tree);

    expect(flattened.map((item) => item.id)).toEqual(['1', '3']);
    expect(options[0]).toMatchObject({
      label: '办公文档',
      value: '1',
      children: [{ label: 'Word', value: '3' }],
    });
  });

  it('选择项透传分类图标，未配置时回落到 null', () => {
    const tree = buildCategoryTree([
      { ...category('1', '0', 1, '办公文档'), icon: 'mdi:briefcase-outline' },
      category('2', '0', 2, '图片'),
    ]);
    const options = categorySelectOptions(tree);

    expect(options[0]?.icon).toBe('mdi:briefcase-outline');
    expect(options[1]?.icon).toBeNull();
  });

  it('排除自身时连整棵子树一起剔除', () => {
    const tree = buildCategoryTree([
      category('1', '0', 1, '办公文档'),
      category('3', '1', 1, 'Word'),
      category('4', '3', 1, 'Word 模板'),
      category('2', '0', 2, '图片'),
    ]);

    const result = excludeCategorySubtree(tree, '1');

    expect(result.map((item) => item.id)).toEqual(['2']);
  });

  it('未指定排除节点时原样返回', () => {
    const tree = buildCategoryTree([category('1', '0', 1, '办公文档')]);

    expect(excludeCategorySubtree(tree)).toBe(tree);
    expect(excludeCategorySubtree(tree, '')).toBe(tree);
  });
});

describe('分享状态实时推导', () => {
  const now = Date.parse('2026-06-01T00:00:00Z');

  it('取消优先于过期与上限', () => {
    expect(
      getShareState(
        share({ isCancelled: true, isExpired: true, isExhausted: true }),
        now,
      ),
    ).toBe('Cancelled');
  });

  it('未取消时按过期时间判定', () => {
    expect(
      getShareState(share({ expireTime: '2026-05-31T23:59:59Z' }), now),
    ).toBe('Expired');
  });

  it('未过期时按访问上限判定', () => {
    expect(getShareState(share({ maxVisit: '3', visitCount: '3' }), now)).toBe(
      'LimitReached',
    );
    expect(getShareState(share({ maxVisit: '3', visitCount: '2' }), now)).toBe(
      'Active',
    );
    expect(getShareState(share(), now)).toBe('Active');
  });

  it('状态元数据覆盖全部推导结果', () => {
    for (const state of [
      'Active',
      'Cancelled',
      'Expired',
      'LimitReached',
    ] as const) {
      expect(shareStatusMeta[state].label.length).toBeGreaterThan(0);
    }
  });
});

describe('展示辅助函数', () => {
  it('分享码脱敏只保留首尾四位', () => {
    expect(maskShareCode('abcdefghijklmnopqrstuv')).toBe('abcd****stuv');
    expect(maskShareCode('short')).toBe('****');
  });

  it('未知状态不抛异常', () => {
    expect(documentStatusTag('Published')).toMatchObject({ label: '已发布' });
    expect(documentStatusTag('Unknown')).toMatchObject({
      color: 'default',
      label: 'Unknown',
    });
  });

  it('文件大小按 1024 进制并保留可读精度', () => {
    expect(formatFileSize('0')).toBe('0 B');
    expect(formatFileSize('512')).toBe('512 B');
    expect(formatFileSize('2048')).toBe('2.0 KB');
    expect(formatFileSize('12345678')).toBe('12 MB');
  });

  it('下载文件名补齐扩展名且不重复追加', () => {
    expect(documentDownloadName('合同', '.docx')).toBe('合同.docx');
    expect(documentDownloadName('合同.docx', '.DOCX')).toBe('合同.docx');
    expect(documentDownloadName('合同', '')).toBe('合同');
  });

  it('文件类型徽标归一化后缀并按类型着色', () => {
    expect(documentFileTypeMeta('.PDF')).toMatchObject({
      color: 'red',
      label: 'PDF',
      surface: 'bg-red-500/10',
    });
    expect(documentFileTypeMeta('.Docx')).toMatchObject({
      color: 'blue',
      label: 'DOCX',
      surface: 'bg-blue-500/10',
    });
    expect(documentFileTypeMeta('xlsx')).toMatchObject({
      color: 'green',
      label: 'XLSX',
      surface: 'bg-emerald-500/10',
    });
    expect(documentFileTypeMeta('log')).toMatchObject({
      color: 'default',
      label: 'LOG',
      surface: 'bg-muted',
    });
    expect(documentFileTypeMeta('')).toMatchObject({
      color: 'default',
      label: 'FILE',
      surface: 'bg-muted',
    });
    expect(documentFileTypeMeta(null)).toMatchObject({
      color: 'default',
      label: 'FILE',
      surface: 'bg-muted',
    });
  });

  it('预览标题栏信息拼接类型与体积', () => {
    expect(documentPreviewHeaderInfo('用户数据.xlsx', 'xlsx', 5011)).toEqual({
      fileName: '用户数据.xlsx',
      meta: 'xlsx · 4.9 KB',
    });
    // 体积未知时不留下残缺分隔符
    expect(documentPreviewHeaderInfo('说明.txt', 'txt')).toEqual({
      fileName: '说明.txt',
      meta: 'txt',
    });
    // 缺少后缀时回退到文件名推断
    expect(documentPreviewHeaderInfo('日志.log', '', 0).meta).toBe('log · 0 B');
    expect(documentPreviewHeaderInfo('无后缀', '').meta).toBe('未知类型');
  });
});
