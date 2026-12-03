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

describe('工作流发起授权接口', () => {
  it('定义和分类查询使用字符串 ID 与 grants 端点', async () => {
    http.get.mockResolvedValue({ resourceId: '9007199254740992' });

    await getFlowStartScope('definition', '9007199254740992');
    await getFlowStartScope('category', '42');

    expect(http.get).toHaveBeenNthCalledWith(
      1,
      '/workflow/definition/9007199254740992/grants',
    );
    expect(http.get).toHaveBeenNthCalledWith(
      2,
      '/workflow/category/42/grants',
    );
  });

  it('保存全量直接授权并原样传递字符串主体 ID', async () => {
    const body = {
      items: [{ actions: '1', subjectId: '9007199254740993', subjectType: 2 }],
      version: 0,
    };

    await saveFlowStartScope('definition', '100', body);

    expect(http.putWithMsg).toHaveBeenCalledWith(
      '/workflow/definition/100/grants',
      body,
    );
  });
});
