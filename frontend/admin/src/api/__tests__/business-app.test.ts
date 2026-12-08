import { beforeEach, describe, expect, it, vi } from 'vitest';

import { businessAppRemove } from '../system/business-app';

const { deleteWithMsg } = vi.hoisted(() => ({ deleteWithMsg: vi.fn() }));

vi.mock('@/runtime', () => ({
  runtime: { http: { deleteWithMsg } },
}));

describe('业务应用 API', () => {
  beforeEach(() => deleteWithMsg.mockReset());

  it('批量删除使用逗号 ID 与后端 {ids} 契约一致', () => {
    businessAppRemove([1, 2]);

    expect(deleteWithMsg).toHaveBeenCalledWith('/system/business-app/1,2');
  });
});
