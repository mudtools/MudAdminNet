import { beforeEach, describe, expect, it, vi } from 'vitest';

import { useDocumentDownload } from '../use-document-download';

const api = vi.hoisted(() => ({
  documentDownload: vi.fn(),
  documentPublicShareContent: vi.fn(),
  documentRecycleDownload: vi.fn(),
}));

const file = vi.hoisted(() => ({ downloadFileFromBlob: vi.fn() }));

vi.mock('@/api/document', () => api);
vi.mock('@/utils/download', () => file);

beforeEach(() => {
  vi.clearAllMocks();
  (
    window as unknown as { message: { error: ReturnType<typeof vi.fn> } }
  ).message = { error: vi.fn() };
  api.documentDownload.mockResolvedValue(new Blob(['document']));
  api.documentRecycleDownload.mockResolvedValue(new Blob(['recycle']));
  api.documentPublicShareContent.mockResolvedValue(new Blob(['share']));
});

describe('文档下载', () => {
  it('普通文档下载并补全文件名扩展名', async () => {
    const { download, downloading } = useDocumentDownload({
      documentId: () => '42',
      fileName: () => '用户数据',
      fileSuffix: () => 'xlsx',
    });

    await download();

    expect(api.documentDownload).toHaveBeenCalledWith('42');
    expect(file.downloadFileFromBlob).toHaveBeenCalledWith({
      fileName: '用户数据.xlsx',
      source: expect.any(Blob),
    });
    expect(downloading.value).toBe(false);
  });

  it('回收站文档走回收站下载端点', async () => {
    const { download } = useDocumentDownload({
      documentId: () => '7',
      fileName: () => '旧文件.docx',
      fileSuffix: () => 'docx',
      recycled: () => true,
    });

    await download();

    expect(api.documentRecycleDownload).toHaveBeenCalledWith('7');
    expect(file.downloadFileFromBlob).toHaveBeenCalledWith({
      fileName: '旧文件.docx',
      source: expect.any(Blob),
    });
  });

  it('匿名分享按分享码下载，不重复追加扩展名', async () => {
    const { download } = useDocumentDownload({
      fileName: () => '分享.pdf',
      fileSuffix: () => 'pdf',
      password: () => '123456',
      shareCode: () => 'public-code',
    });

    await download();

    expect(api.documentPublicShareContent).toHaveBeenCalledWith({
      code: 'public-code',
      download: true,
      password: '123456',
    });
    expect(file.downloadFileFromBlob).toHaveBeenCalledWith({
      fileName: '分享.pdf',
      source: expect.any(Blob),
    });
  });

  it('缺少文档标识时提示且不请求接口', async () => {
    const { download } = useDocumentDownload({ fileName: () => 'a.txt' });

    await download();

    expect(api.documentDownload).not.toHaveBeenCalled();
    expect(
      (window as unknown as { message: { error: ReturnType<typeof vi.fn> } })
        .message.error,
    ).toHaveBeenCalledWith('缺少文档标识，无法下载');
  });

  it('下载失败时提示错误信息并复位 loading', async () => {
    api.documentDownload.mockRejectedValue(new Error('下载失败'));
    const { download, downloading } = useDocumentDownload({
      documentId: () => '1',
      fileName: () => 'a.txt',
      fileSuffix: () => 'txt',
    });

    await download();

    expect(file.downloadFileFromBlob).not.toHaveBeenCalled();
    expect(
      (window as unknown as { message: { error: ReturnType<typeof vi.fn> } })
        .message.error,
    ).toHaveBeenCalledWith('下载失败');
    expect(downloading.value).toBe(false);
  });
});
