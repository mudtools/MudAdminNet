import { beforeEach, describe, expect, it, vi } from 'vitest';

import { getFlowStartScope, saveFlowStartScope } from '../start-scope';

const http = vi.hoisted(() => ({
  get: vi.fn(),
  putWithMsg: vi.fn(),
}));

vi.mock('@/runtime', () => ({ runtime: { http } }));

beforeEach(() => {
  vi.clearAllMocks();
});

describe('工作流发起范围接口', () => {
  it('定义和分类查询使用字符串 ID 与对应端点', async () => {
    http.get.mockResolvedValue({ targetId: '9007199254740992' });

    await getFlowStartScope('definition', '9007199254740992');
    await getFlowStartScope('category', '42');

    expect(http.get).toHaveBeenNthCalledWith(
      1,
      '/workflow/definition/9007199254740992/start-scope',
    );
    expect(http.get).toHaveBeenNthCalledWith(
      2,
      '/workflow/category/42/start-scope',
    );
  });

  it('保存全量直接范围并原样传递字符串主体 ID', async () => {
    const body = {
      allUsers: false,
      deptIds: ['510'],
      roleIds: ['9007199254740992'],
      userIds: ['9007199254740993'],
    };

    await saveFlowStartScope('definition', '100', body);

    expect(http.putWithMsg).toHaveBeenCalledWith(
      '/workflow/definition/100/start-scope',
      body,
    );
  });
});
