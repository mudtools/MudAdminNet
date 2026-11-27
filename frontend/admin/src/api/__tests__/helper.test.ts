import { serializeQueryParams } from '@mud/contracts/http';
import { beforeEach, describe, expect, it, vi } from 'vitest';

const { post } = vi.hoisted(() => ({ post: vi.fn() }));

vi.mock('@/runtime', () => ({
  runtime: { http: { post } },
}));

vi.mock('@/locales', () => ({
  $t: (key: string) => key,
}));

vi.mock('@/stores', () => ({
  useAuthStore: () => ({ logout: vi.fn() }),
}));

const { commonExport } = await import('@/api/helper');

/** 取出第 n 次调用的 (url, body, config) */
function callOf(index = 0) {
  const call = post.mock.calls[index];
  if (!call) {
    throw new Error(`第 ${index} 次 post 调用不存在`);
  }

  return { url: call[0], body: call[1], config: call[2] };
}

describe('commonExport', () => {
  beforeEach(() => post.mockReset());

  it('筛选条件走 query（params）而非 body，并显式传序列化器', async () => {
    const data = { userName: 'admin', params: { beginTime: '2026-01-01' } };

    await commonExport('/system/user/export', data);

    expect(post).toHaveBeenCalledTimes(1);
    const { url, body, config } = callOf();
    expect(url).toBe('/system/user/export');
    expect(body).toEqual({});
    expect(config.params).toBe(data);
    expect(config.paramsSerializer).toBe(serializeQueryParams);
    expect(config.responseType).toBe('blob');
    expect(config.isTransformResponse).toBe(false);
  });

  it('导出超时放宽到 60s（全局 10s 无法完成大报表下载）', async () => {
    await commonExport('/monitor/operlog/export', {});

    expect(callOf().config.timeout).toBe(60_000);
  });

  it('序列化后的 query 含 params[beginTime] 且数组为重复键', async () => {
    const data = { businessTypes: [1, 2], params: { beginTime: '2026-01-01' } };
    await commonExport('/system/user/export', data);

    const query = serializeQueryParams(data);
    expect(query).toContain('params%5BbeginTime%5D=2026-01-01');
    expect(query).toContain('businessTypes=1&businessTypes=2');
  });
});
