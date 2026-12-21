import { beforeEach, describe, expect, it, vi } from 'vitest';

import { ossDownload, ossList, ossPresignedUrl, ossRemove } from '../index';

const http = vi.hoisted(() => ({
  delete: vi.fn(),
  deleteWithMsg: vi.fn(),
  get: vi.fn(),
  post: vi.fn(),
}));

vi.mock('@/runtime', () => ({ runtime: { http } }));

beforeEach(() => {
  vi.clearAllMocks();
});

describe('OSS API', () => {
  it('预签名地址按 ID 拼接并透传可选过期秒数', async () => {
    await ossPresignedUrl('9007199254740993', 600);

    expect(http.get).toHaveBeenCalledWith(
      '/resource/oss/presignedUrl/9007199254740993',
      { params: { expireSeconds: 600 } },
    );
  });

  it('未传过期秒数时不携带 params，由服务端默认值兜底', async () => {
    await ossPresignedUrl('9007199254740993');

    expect(http.get).toHaveBeenCalledWith(
      '/resource/oss/presignedUrl/9007199254740993',
      { params: undefined },
    );
  });

  it('下载要求 Blob 响应且不做响应转换', async () => {
    await ossDownload('9007199254740993');

    expect(http.get).toHaveBeenCalledWith(
      '/resource/oss/download/9007199254740993',
      {
        isTransformResponse: false,
        responseType: 'blob',
        timeout: 30_000,
      },
    );
  });

  it('列表与删除复用同一资源前缀', async () => {
    await ossList({ pageNum: 1, pageSize: 10 });
    await ossRemove(['9007199254740993']);

    expect(http.get).toHaveBeenCalledWith('/resource/oss/list', {
      params: { pageNum: 1, pageSize: 10 },
    });
    expect(http.deleteWithMsg).toHaveBeenCalledWith(
      '/resource/oss/9007199254740993',
    );
  });
});
