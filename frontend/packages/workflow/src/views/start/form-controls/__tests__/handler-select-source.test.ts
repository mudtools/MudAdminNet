import type {
  SelectorGroup,
  SelectorItem,
  SelectorSource,
} from '@mud/selectors';

import type { WorkflowFormRuntimeApi } from '../../../api.js';

import { clearSelectorCache } from '@mud/selectors';
import { beforeEach, describe, expect, it, vi } from 'vitest';

import {
  createHandlerSelectorSource,
  handlerSelectorSourceId,
} from '../handler-select-source';

const handlers = vi.hoisted(() => ({
  resolveHandlers: vi.fn(),
  searchHandlers: vi.fn(),
}));

function createApi(): WorkflowFormRuntimeApi {
  return {
    resolveHandlers: handlers.resolveHandlers,
    searchHandlers: handlers.searchHandlers,
  } as unknown as WorkflowFormRuntimeApi;
}

/** 本实现固定提供 groups/available，测试里收敛成必选便于直接调用。 */
type HandlerSource = SelectorSource & {
  available(): boolean;
  groups(): Promise<SelectorGroup[]>;
};

function createSource(
  api: null | WorkflowFormRuntimeApi,
  handlerType: '用户' | '部门',
): HandlerSource {
  return createHandlerSelectorSource(api, handlerType) as HandlerSource;
}

beforeEach(() => {
  clearSelectorCache();
  handlers.resolveHandlers.mockReset();
  handlers.searchHandlers.mockReset();
});

describe('办理人选择数据源', () => {
  it('按办理人类型生成稳定的数据源标识', () => {
    expect(handlerSelectorSourceId('用户')).toBe('workflow-handler:用户');
    expect(handlerSelectorSourceId('部门')).toBe('workflow-handler:部门');
  });

  it('无表单接口时声明不可用且不发起请求', async () => {
    const source = createSource(null, '用户');
    expect(source.available()).toBe(false);

    const page = await source.search({
      keyword: '张',
      pageNum: 1,
      pageSize: 20,
    });
    expect(page).toEqual({ rows: [], total: 0 });
    expect(handlers.searchHandlers).not.toHaveBeenCalled();

    expect(await source.groups()).toEqual([]);
    expect(await source.resolve(['1'])).toEqual([]);
  });

  it('检索透传关键字/分组/分页并映射为选择项', async () => {
    handlers.searchHandlers.mockResolvedValue({
      groups: [],
      rows: [
        {
          groupName: '研发部',
          handlerCode: 'zhangsan',
          handlerName: '张三',
          storageId: '2',
        },
        { handlerCode: 'lisi', handlerName: null, storageId: '3' },
      ],
      total: 2,
    });
    const source = createSource(createApi(), '部门');

    const page = await source.search({
      groupId: '10',
      keyword: '张',
      pageNum: 2,
      pageSize: 10,
    });

    expect(handlers.searchHandlers).toHaveBeenCalledWith({
      groupId: '10',
      handlerName: '张',
      handlerType: '部门',
      pageNum: 2,
      pageSize: 10,
    });
    expect(page.total).toBe(2);
    expect(page.rows[0]).toMatchObject({
      description: '研发部',
      key: '2',
      label: '张三',
      raw: {
        groupName: '研发部',
        handlerCode: 'zhangsan',
        handlerName: '张三',
        storageId: '2',
      },
    });
    // 名称缺失时退回编码，保证可辨识
    expect(page.rows[1]?.label).toBe('lisi');
  });

  it('分组树只拉取一次并缓存，检索结果可刷新缓存', async () => {
    handlers.searchHandlers.mockResolvedValue({
      groups: [{ children: undefined, key: '1', label: '总部' }],
      rows: [],
      total: 0,
    });
    const source = createSource(createApi(), '用户');

    expect(await source.groups()).toEqual([
      { children: undefined, key: '1', label: '总部' },
    ]);
    expect(await source.groups()).toEqual([
      { children: undefined, key: '1', label: '总部' },
    ]);
    expect(handlers.searchHandlers).toHaveBeenCalledTimes(1);
    expect(handlers.searchHandlers).toHaveBeenCalledWith({
      handlerType: '用户',
      pageNum: 1,
      pageSize: 1,
    });

    // 后续检索带回新分组时刷新缓存
    handlers.searchHandlers.mockResolvedValue({
      groups: [{ children: undefined, key: '9', label: '分公司' }],
      rows: [],
      total: 0,
    });
    await source.search({ keyword: '', pageNum: 1, pageSize: 20 });
    expect(await source.groups()).toEqual([
      { children: undefined, key: '9', label: '分公司' },
    ]);
  });

  it('按 key 水合已选对象', async () => {
    handlers.resolveHandlers.mockImplementation(async (keys: string[]) =>
      keys.map((key) => ({
        handlerCode: key,
        handlerName: `人员${key}`,
        storageId: key,
      })),
    );
    const source = createSource(createApi(), '用户');

    const items: SelectorItem[] = await source.resolve(['7', '8']);
    expect(items.map((item) => item.label)).toEqual(['人员7', '人员8']);

    // 空 key 不触发请求
    expect(await source.resolve([])).toEqual([]);
    expect(handlers.resolveHandlers).toHaveBeenCalledTimes(1);
  });
});
