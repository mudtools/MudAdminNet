import type { MobileApi } from '@/api/client';
import type { SelectorGroup, SelectorSource } from '@mud/selectors';

import { createAppHandlerSelectorSource } from '@/services/handler-select-source';
import { clearSelectorCache } from '@mud/selectors';
import { beforeEach, describe, expect, it, vi } from 'vitest';

type AppHandlerSource = SelectorSource & {
  groups(): Promise<SelectorGroup[]>;
};

const handlers = vi.hoisted(() => ({
  feedback: vi.fn(),
  options: vi.fn(),
}));

function createApi(): MobileApi {
  return {
    formHandlerFeedback: handlers.feedback,
    formHandlerOptions: handlers.options,
  } as unknown as MobileApi;
}

beforeEach(() => {
  clearSelectorCache();
  handlers.feedback.mockReset();
  handlers.options.mockReset();
});

describe('移动端办理人数据源', () => {
  it('按类型透传检索条件并映射为选择项', async () => {
    handlers.options.mockResolvedValue({
      groups: [],
      rows: [
        {
          groupName: '研发部',
          handlerCode: 'zhangsan',
          handlerName: '张三',
          storageId: '2',
        },
      ],
      total: 1,
    });
    const source = createAppHandlerSelectorSource(createApi(), '部门');

    const page = await source.search({
      groupId: '10',
      keyword: '张',
      pageNum: 1,
      pageSize: 20,
    });

    expect(handlers.options).toHaveBeenCalledWith({
      groupId: '10',
      handlerName: '张',
      handlerType: '部门',
      pageNum: 1,
      pageSize: 20,
    });
    expect(page.rows[0]).toMatchObject({
      description: '研发部',
      key: '2',
      label: '张三',
    });
  });

  it('分组树按类型缓存，只请求一次', async () => {
    handlers.options.mockResolvedValue({
      groups: [{ key: '1', label: '总部' }],
      rows: [],
      total: 0,
    });
    const source: AppHandlerSource = createAppHandlerSelectorSource(
      createApi(),
      '用户',
    );

    expect(await source.groups()).toEqual([{ key: '1', label: '总部' }]);
    expect(await source.groups()).toEqual([{ key: '1', label: '总部' }]);
    expect(handlers.options).toHaveBeenCalledTimes(1);
    expect(handlers.options).toHaveBeenCalledWith({
      handlerType: '用户',
      pageNum: 1,
      pageSize: 1,
    });
  });

  it('水合走 feedback 接口，空 key 不请求', async () => {
    handlers.feedback.mockImplementation(async (keys: string[]) =>
      keys.map((key) => ({ handlerName: `人员${key}`, storageId: key })),
    );
    const source = createAppHandlerSelectorSource(createApi(), '用户');

    const items = await source.resolve(['7']);
    expect(items.map((item) => item.label)).toEqual(['人员7']);
    expect(await source.resolve([])).toEqual([]);
    expect(handlers.feedback).toHaveBeenCalledTimes(1);
  });
});
