import { beforeEach, describe, expect, it, vi } from 'vitest';

import {
  operLogClean,
  operLogDelete,
  operLogExport,
  operLogList,
} from '../index';

const http = vi.hoisted(() => ({
  deleteWithMsg: vi.fn(),
  get: vi.fn(),
}));

const { commonExport } = vi.hoisted(() => ({ commonExport: vi.fn() }));

vi.mock('@/runtime', () => ({ runtime: { http } }));

vi.mock('@/api/helper', () => ({ commonExport }));

beforeEach(() => {
  vi.clearAllMocks();
});

describe('操作日志 API', () => {
  it('列表透传分页、三端筛选与嵌套时间区间参数', async () => {
    const params = {
      clientKey: 'mud-app-2026',
      deviceType: 'app',
      pageNum: 1,
      pageSize: 20,
      params: {
        beginTime: '2026-01-01T00:00:00.000Z',
        endTime: '2026-01-02T00:00:00.000Z',
      },
      status: 1,
    };

    await operLogList(params);

    expect(http.get).toHaveBeenCalledWith('/monitor/operlog/list', {
      params,
    });
  });

  it('批量删除拼接多个 id', async () => {
    await operLogDelete(['1', '2']);

    expect(http.deleteWithMsg).toHaveBeenCalledWith('/monitor/operlog/1,2');
  });

  it('清空全部操作日志', async () => {
    await operLogClean();

    expect(http.deleteWithMsg).toHaveBeenCalledWith('/monitor/operlog/clean');
  });

  it('导出委托公共导出并透传筛选条件', async () => {
    const query = {
      clientKey: 'mud-admin-2026',
      params: { beginTime: '2026-01-01T00:00:00.000Z' },
    };

    await operLogExport(query);

    expect(commonExport).toHaveBeenCalledWith('/monitor/operlog/export', query);
  });
});
