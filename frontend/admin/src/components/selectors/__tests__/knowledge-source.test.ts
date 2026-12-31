import { beforeEach, describe, expect, it, vi } from 'vitest';

import { fetchAllRows, initialResolvePageSize } from '../fetch-all';
import { createKnowledgeSelectorSource } from '../sources/knowledge';

const mocks = vi.hoisted(() => ({
  aiKnowledgeList: vi.fn(),
  hasAccessByCodes: vi.fn(),
}));

vi.mock('@/api/ai/knowledge', () => ({
  aiKnowledgeList: mocks.aiKnowledgeList,
}));
vi.mock('@/components/access', () => ({
  useAccess: () => ({ hasAccessByCodes: mocks.hasAccessByCodes }),
}));

beforeEach(() => {
  vi.clearAllMocks();
  mocks.hasAccessByCodes.mockReturnValue(true);
});

describe('回显分页拉全', () => {
  it('首页已取全时不额外翻页', async () => {
    const fetchPage = vi.fn(async () => ({
      rows: [{ id: '1' }],
      total: 1,
    }));
    await expect(fetchAllRows(fetchPage, 20)).resolves.toEqual([{ id: '1' }]);
    expect(fetchPage).toHaveBeenCalledTimes(1);
  });

  it('总数超过首页条数时按满页大小重取并续翻直到取全', async () => {
    const all = Array.from({ length: 600 }, (_, index) => `row-${index}`);
    const fetchPage = vi.fn(async (page: number, pageSize: number) => ({
      rows: all.slice((page - 1) * pageSize, page * pageSize),
      total: all.length,
    }));
    // 首页页大小 2 只返回 2 条，但总数 600：需要按满页大小重取第 1 页再取第 2 页
    const rows = await fetchAllRows(fetchPage, 2);
    expect(rows).toHaveLength(600);
    expect(rows[0]).toBe('row-0');
    expect(rows[599]).toBe('row-599');
    expect(fetchPage).toHaveBeenNthCalledWith(1, 1, 2);
    expect(fetchPage).toHaveBeenNthCalledWith(2, 1, 500);
    expect(fetchPage).toHaveBeenNthCalledWith(3, 2, 500);
  });

  it('首页页大小至少 20 且不超过 500', () => {
    expect(initialResolvePageSize(1)).toBe(20);
    expect(initialResolvePageSize(120)).toBe(120);
    expect(initialResolvePageSize(900)).toBe(500);
  });
});

describe('知识库选择器数据源', () => {
  it('权限、能力与回显映射', async () => {
    mocks.aiKnowledgeList.mockResolvedValue({
      rows: [{ code: 'K1', id: '9', name: '制度库', status: '0' }],
      total: 1,
    });
    const source = createKnowledgeSelectorSource();

    expect(source.available?.()).toBe(true);
    expect(source.capabilities).toEqual({ group: false, resolve: true });

    await expect(source.resolve([])).resolves.toEqual([]);
    expect(mocks.aiKnowledgeList).not.toHaveBeenCalled();

    const rows = await source.resolve(['9']);
    expect(mocks.aiKnowledgeList).toHaveBeenCalledWith({
      ids: '9',
      pageNum: 1,
      pageSize: 20,
    });
    expect(rows).toEqual([
      {
        description: 'K1',
        key: '9',
        label: '制度库',
        raw: { code: 'K1', id: '9', name: '制度库', status: '0' },
        status: '0',
      },
    ]);
  });

  it('检索透传关键词、状态与分页', async () => {
    mocks.aiKnowledgeList.mockResolvedValue({ rows: [], total: 0 });
    const source = createKnowledgeSelectorSource();

    await source.search({
      keyword: '制度',
      pageNum: 2,
      pageSize: 10,
      status: '1',
    });
    expect(mocks.aiKnowledgeList).toHaveBeenCalledWith({
      keyword: '制度',
      pageNum: 2,
      pageSize: 10,
      status: '1',
    });
  });

  it('无权限时声明不可用', () => {
    mocks.hasAccessByCodes.mockReturnValue(false);
    expect(createKnowledgeSelectorSource().available?.()).toBe(false);
  });
});
