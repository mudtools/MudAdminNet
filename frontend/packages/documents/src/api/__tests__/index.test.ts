import type { AlovaInstanceType } from '@mud/contracts/http';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import { createDocumentApi } from '../index';

const fakeHttp = {
  delete: vi.fn(),
  get: vi.fn(),
  post: vi.fn(),
  put: vi.fn(),
};

const api = createDocumentApi(fakeHttp as unknown as AlovaInstanceType);

beforeEach(() => {
  vi.resetAllMocks();
  fakeHttp.delete.mockResolvedValue(undefined);
  fakeHttp.get.mockResolvedValue(undefined);
  fakeHttp.post.mockResolvedValue(undefined);
  fakeHttp.put.mockResolvedValue(undefined);
});

function lastPostConfig(): Record<string, unknown> {
  return (fakeHttp.post.mock.calls.at(-1)?.[2] ?? {}) as Record<
    string,
    unknown
  >;
}

describe('文档 API 工厂', () => {
  it('上传接口组装 FormData 并透传进度百分比', async () => {
    const progress = vi.fn();
    const file = new File(['content'], 'a.pdf', {
      type: 'application/pdf',
    });
    await api.documentUpload(
      {
        categoryId: '3',
        file,
        name: '  报告  ',
        tagIds: ['1', '2'],
      },
      progress,
    );

    expect(fakeHttp.post.mock.calls[0]?.[0]).toBe('/document/upload');
    const form = fakeHttp.post.mock.calls[0]?.[1] as FormData;
    expect(form.get('file')).toBeTruthy();
    expect(form.get('name')).toBe('报告');
    expect(form.get('categoryId')).toBe('3');
    expect(form.getAll('tagIds')).toEqual(['1', '2']);
    const config = lastPostConfig();
    expect(config.headers).toEqual({
      'Content-Type': 'multipart/form-data;charset=UTF-8',
    });
    expect(config.timeout).toBe(5 * 60 * 1000);

    const onProgress = config.onUploadProgress as (event: {
      loaded: number;
      total?: number;
    }) => void;
    onProgress({ loaded: 50, total: 200 });
    expect(progress).toHaveBeenCalledWith(25);
    onProgress({ loaded: 300, total: 200 });
    expect(progress).toHaveBeenCalledWith(100);
    const calls = progress.mock.calls.length;
    onProgress({ loaded: 10 });
    expect(progress).toHaveBeenCalledTimes(calls);
  });

  it('上传未传 name 或传 Blob 时使用兜底文件名且不写 name 字段', async () => {
    await api.documentUpload({
      categoryId: '0',
      file: new Blob(['x']),
      tagIds: [],
    });

    const form = fakeHttp.post.mock.calls[0]?.[1] as FormData;
    expect(form.has('name')).toBe(false);
    expect(form.get('file')).toBeTruthy();
  });

  it('分享创建把 maxVisit 归一化为字符串或 null', async () => {
    await api.documentShareCreate({ documentId: 'd1' });
    expect(fakeHttp.post.mock.calls[0]?.[1]).toEqual({
      documentId: 'd1',
      maxVisit: null,
    });

    await api.documentShareCreate({
      documentId: 'd1',
      maxVisit: '12',
      password: '',
    });
    expect(fakeHttp.post.mock.calls[1]?.[1]).toEqual({
      documentId: 'd1',
      maxVisit: '12',
      password: '',
    });
  });

  it('公开分享接口不携带令牌并关闭默认错误提示', async () => {
    await api.documentPublicShareResolve({ code: 'SC-1', password: '' });
    expect(fakeHttp.post.mock.calls[0]?.[0]).toBe(
      '/document/public/share/resolve',
    );
    expect(fakeHttp.post.mock.calls[0]?.[1]).toEqual({
      code: 'SC-1',
      password: null,
    });
    expect(lastPostConfig()).toEqual({
      errorMessageMode: 'none',
      skipUnauthorizedHandler: true,
      withToken: false,
    });

    await api.documentPublicShareContent({
      code: 'SC-1',
      download: true,
      password: 'pwd',
    });
    expect(lastPostConfig()).toEqual({
      errorMessageMode: 'none',
      isTransformResponse: false,
      responseType: 'blob',
      skipUnauthorizedHandler: true,
      timeout: 5 * 60 * 1000,
      withToken: false,
    });
  });

  it('模板下载返回原生响应配置，导出与预览使用 Blob 配置', async () => {
    await api.documentCategoryImportTemplate();
    expect(fakeHttp.get.mock.calls[0]?.[0]).toBe(
      '/document/category/import/template',
    );
    expect(fakeHttp.get.mock.calls[0]?.[1]).toEqual({
      isReturnNativeResponse: true,
      isTransformResponse: false,
      responseType: 'blob',
      timeout: 60 * 1000,
    });

    await api.documentCategoryImportTreeTemplate();
    expect(fakeHttp.get.mock.calls[1]?.[1]).toEqual({
      isReturnNativeResponse: true,
      isTransformResponse: false,
      responseType: 'blob',
      timeout: 60 * 1000,
    });

    await api.documentPreview('9');
    expect(fakeHttp.get.mock.calls[2]?.[0]).toBe('/document/9/preview');
    expect(fakeHttp.get.mock.calls[2]?.[1]).toEqual({
      isTransformResponse: false,
      responseType: 'blob',
      timeout: 5 * 60 * 1000,
    });

    await api.documentExport({ keyword: 'a' });
    expect(fakeHttp.get.mock.calls[3]?.[1]).toEqual({
      isTransformResponse: false,
      params: { keyword: 'a' },
      responseType: 'blob',
      timeout: 60 * 1000,
    });
  });

  it('删除与恢复类接口使用正确的路径与请求体', async () => {
    await api.documentRemove(['1', '2']);
    expect(fakeHttp.delete.mock.calls[0]?.[0]).toBe('/document/1,2');

    await api.documentRecyclePurge(['3', '4']);
    expect(fakeHttp.delete.mock.calls[1]).toEqual([
      '/document/recycle/purge',
      { ids: ['3', '4'] },
    ]);

    await api.documentShareCancel('s1', 7);
    expect(fakeHttp.put.mock.calls[0]).toEqual([
      '/document/share/s1/cancel',
      undefined,
      { params: { version: 7 } },
    ]);
  });
});
