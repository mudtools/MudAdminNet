import { beforeEach, describe, expect, it, vi } from 'vitest';

import {
  documentArchive,
  documentBatchDownload,
  documentDownload,
  documentList,
  documentPermissions,
  documentPreview,
  documentPublicShareContent,
  documentPublicShareResolve,
  documentPublish,
  documentSetPermissions,
  documentShareCancel,
  documentShareCreate,
  documentUpload,
} from '../index';

const http = vi.hoisted(() => ({
  deleteWithMsg: vi.fn(),
  get: vi.fn(),
  post: vi.fn(),
  postWithMsg: vi.fn(),
  putWithMsg: vi.fn(),
}));

vi.mock('@/runtime', () => ({ runtime: { http } }));

beforeEach(() => {
  vi.clearAllMocks();
});

describe('文档中心 API', () => {
  it('列表保留字符串 ID 筛选条件并透传分页', async () => {
    await documentList({
      categoryId: '1761400000000020001',
      pageNum: 2,
      pageSize: 20,
      status: 'Published',
      tagIds: ['11', '12'],
    });

    expect(http.get).toHaveBeenCalledWith('/document/list', {
      params: {
        categoryId: '1761400000000020001',
        pageNum: 2,
        pageSize: 20,
        status: 'Published',
        tagIds: ['11', '12'],
      },
    });
  });

  it('预览、下载与批量下载均要求 Blob 响应', async () => {
    await documentPreview('9007199254740993');
    await documentDownload('9007199254740993');
    await documentBatchDownload(['9007199254740993', '9007199254740994']);

    expect(http.get).toHaveBeenNthCalledWith(
      1,
      '/document/9007199254740993/preview',
      expect.objectContaining({ responseType: 'blob' }),
    );
    expect(http.get).toHaveBeenNthCalledWith(
      2,
      '/document/9007199254740993/download',
      expect.objectContaining({ responseType: 'blob' }),
    );
    expect(http.post).toHaveBeenCalledWith(
      '/document/batch/download',
      { ids: ['9007199254740993', '9007199254740994'] },
      expect.objectContaining({ responseType: 'blob' }),
    );
  });

  it('上传使用 multipart 并保留字符串分类、标签 ID', async () => {
    const file = new File(['hello'], '说明.docx', {
      type: 'application/vnd.openxmlformats-officedocument.wordprocessingml.document',
    });
    await documentUpload({
      categoryId: '100',
      file,
      name: '项目说明',
      tagIds: ['200', '201'],
    });

    const [url, formData] = http.postWithMsg.mock.calls[0] ?? [];
    expect(url).toBe('/document/upload');
    expect(formData).toBeInstanceOf(FormData);
    expect((formData.get('file') as File).name).toBe('说明.docx');
    expect(formData.get('name')).toBe('项目说明');
    expect(formData.get('categoryId')).toBe('100');
    expect(formData.getAll('tagIds')).toEqual(['200', '201']);
  });

  it('创建分享将访问上限序列化为字符串', async () => {
    await documentShareCreate({
      documentId: '9007199254740993',
      maxVisit: '10',
    });

    expect(http.postWithMsg).toHaveBeenCalledWith('/document/share', {
      documentId: '9007199254740993',
      maxVisit: '10',
    });
  });

  it('ACL 保存使用文档版本与完整动作矩阵', async () => {
    const payload = {
      permissions: [
        {
          canDelete: false,
          canDownload: true,
          canEdit: false,
          canShare: true,
          canView: true,
          subjectId: '300',
          subjectType: 'Role' as const,
        },
      ],
      version: 7,
    };
    await documentPermissions('400');
    await documentSetPermissions('400', payload);

    expect(http.get).toHaveBeenCalledWith('/document/400/permissions');
    expect(http.putWithMsg).toHaveBeenCalledWith(
      '/document/400/permissions',
      payload,
    );
  });

  it('发布、归档与取消分享携带版本号并区分重新发布', async () => {
    await documentPublish('400', 7);
    await documentArchive('400', 8, true);
    await documentArchive('400', 9, false);
    await documentShareCancel('500', 3);

    expect(http.postWithMsg).toHaveBeenNthCalledWith(
      1,
      '/document/400/publish',
      undefined,
      { params: { version: 7 } },
    );
    expect(http.postWithMsg).toHaveBeenNthCalledWith(
      2,
      '/document/400/archive',
      undefined,
      { params: { archived: true, version: 8 } },
    );
    expect(http.postWithMsg).toHaveBeenNthCalledWith(
      3,
      '/document/400/archive',
      undefined,
      { params: { archived: false, version: 9 } },
    );
    expect(http.putWithMsg).toHaveBeenCalledWith(
      '/document/share/500/cancel',
      undefined,
      { params: { version: 3 } },
    );
  });

  it('匿名分享密码只通过 POST Body 提交且不携带令牌', async () => {
    await documentPublicShareResolve({
      code: 'public-code',
      password: '123456',
    });
    await documentPublicShareContent({
      code: 'public-code',
      download: false,
      password: '123456',
    });

    expect(http.post).toHaveBeenNthCalledWith(
      1,
      '/document/public/share/resolve',
      { code: 'public-code', password: '123456' },
      expect.objectContaining({
        skipUnauthorizedHandler: true,
        withToken: false,
      }),
    );
    expect(http.post).toHaveBeenNthCalledWith(
      2,
      '/document/public/share/content',
      { code: 'public-code', download: false, password: '123456' },
      expect.objectContaining({
        responseType: 'blob',
        skipUnauthorizedHandler: true,
        withToken: false,
      }),
    );
  });
});
