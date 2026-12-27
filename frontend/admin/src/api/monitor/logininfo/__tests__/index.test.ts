import { beforeEach, describe, expect, it, vi } from 'vitest';

import {
  loginInfoClean,
  loginInfoExport,
  loginInfoList,
  loginInfoRemove,
  userUnlock,
} from '../index';

const http = vi.hoisted(() => ({
  deleteWithMsg: vi.fn(),
  get: vi.fn(),
  postWithMsg: vi.fn(),
}));

const { commonExport } = vi.hoisted(() => ({ commonExport: vi.fn() }));

vi.mock('@/runtime', () => ({ runtime: { http } }));

vi.mock('@/api/helper', () => ({ commonExport }));

beforeEach(() => {
  vi.clearAllMocks();
});

describe('登录日志 API', () => {
  it('列表透传分页与平台/设备类型筛选参数', async () => {
    const params = {
      clientKey: 'mud-biz-2026',
      deviceType: 'app',
      pageNum: 1,
      pageSize: 20,
      status: '0',
    };

    await loginInfoList(params);

    expect(http.get).toHaveBeenCalledWith('/monitor/loginInfo/list', {
      params,
    });
  });

  it('解锁走 POST 请求体并保留特殊字符', async () => {
    await userUnlock('张 三/#');

    expect(http.postWithMsg).toHaveBeenCalledWith('/monitor/loginInfo/unlock', {
      userName: '张 三/#',
    });
  });

  it('批量删除拼接多个 id', async () => {
    await loginInfoRemove(['1', '2']);

    expect(http.deleteWithMsg).toHaveBeenCalledWith('/monitor/loginInfo/1,2');
  });

  it('清空全部登录日志', async () => {
    await loginInfoClean();

    expect(http.deleteWithMsg).toHaveBeenCalledWith('/monitor/loginInfo/clean');
  });

  it('导出委托公共导出并透传筛选条件', async () => {
    await loginInfoExport({ clientKey: 'mud-admin-2026' });

    expect(commonExport).toHaveBeenCalledWith('/monitor/loginInfo/export', {
      clientKey: 'mud-admin-2026',
    });
  });
});
