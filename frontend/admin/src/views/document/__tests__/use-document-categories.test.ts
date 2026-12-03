import { beforeEach, describe, expect, it, vi } from 'vitest';

import { buildCategoryTree } from '../shared';
import { useDocumentCategories } from '../use-document-categories';

const api = vi.hoisted(() => ({ documentCategoryTree: vi.fn() }));

vi.mock('@/api/document', () => api);

const flatCategories = [
  {
    children: [],
    code: 'OFFICE',
    id: '1',
    isSystem: true,
    name: '办公文档',
    parentId: '0',
    sort: 1,
    version: 1,
  },
  {
    children: [],
    code: 'WORD',
    id: '2',
    isSystem: true,
    name: 'Word',
    parentId: '1',
    sort: 1,
    version: 1,
  },
];

beforeEach(() => {
  vi.clearAllMocks();
  useDocumentCategories().invalidate();
});

describe('文档分类共享数据源', () => {
  it('并发调用只发起一次请求并共享结果', async () => {
    let resolveRequest!: (value: unknown) => void;
    api.documentCategoryTree.mockReturnValue(
      new Promise((resolve) => {
        resolveRequest = resolve;
      }),
    );

    const { categories, load } = useDocumentCategories();
    const first = load();
    const second = load();

    expect(api.documentCategoryTree).toHaveBeenCalledTimes(1);
    resolveRequest(flatCategories);
    await Promise.all([first, second]);

    expect(categories.value.map((item) => item.id)).toEqual(['1']);
    expect(categories.value[0]?.children?.map((item) => item.id)).toEqual([
      '2',
    ]);
  });

  it('命中缓存不重复请求，失效后重新拉取', async () => {
    api.documentCategoryTree.mockResolvedValue(flatCategories);
    const { load } = useDocumentCategories();

    await load();
    await load();
    expect(api.documentCategoryTree).toHaveBeenCalledTimes(1);

    useDocumentCategories().invalidate();
    await load();
    expect(api.documentCategoryTree).toHaveBeenCalledTimes(2);
  });

  it('请求失败时抛出异常且不写入缓存', async () => {
    api.documentCategoryTree.mockRejectedValue(new Error('网络异常'));
    const { categories, load } = useDocumentCategories();

    await expect(load()).rejects.toThrow('网络异常');
    expect(categories.value).toEqual([]);
  });

  it('可由分类管理页回填最新树并命中缓存', async () => {
    api.documentCategoryTree.mockResolvedValue([]);
    const { categories, load, setCategories } = useDocumentCategories();

    await load();
    expect(categories.value).toEqual([]);

    setCategories(buildCategoryTree(flatCategories));
    expect(categories.value.map((item) => item.id)).toEqual(['1']);

    await load();
    expect(api.documentCategoryTree).toHaveBeenCalledTimes(1);
  });
});
