import { beforeEach, describe, expect, it, vi } from 'vitest';

import { myBusinessApps } from '../system/business-app';

const { get } = vi.hoisted(() => ({ get: vi.fn() }));

vi.mock('@/runtime', () => ({
  runtime: { http: { get } },
}));

describe('业务应用 API', () => {
  beforeEach(() => get.mockReset());

  it('我的应用使用独立只读端点', () => {
    myBusinessApps();

    expect(get).toHaveBeenCalledWith('/system/business-app/my');
  });
});
