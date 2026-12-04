import { beforeEach, describe, expect, it, vi } from 'vitest';

import { useDocumentDownload } from '../use-document-download';

const api = vi.hoisted(() => ({
  documentDownload: vi.fn(),
  documentPublicShareContent: vi.fn(),
  documentRecycleDownload: vi.fn(),
}));

const save = vi.hoisted(() => vi.fn());
const notifyError = vi.hoisted(() => vi.fn());

beforeEach(() => {
  vi.clearAllMocks();
  api.documentDownload.mockResolvedValue(new Blob(['document']));
  api.documentRecycleDownload.mockResolvedValue(new Blob(['recycle']));
  api.documentPublicShareContent.mockResolvedValue(new Blob(['share']));
});

describe('文档下载工厂', () => {
  it('普通文档下载并补全文件名扩展名', async () => {
    const { download, downloading } = useDocumentDownload({
      api,
      documentId: () => '42',
      fileName: () => '用户数据',
      fileSuffix: () => 'xlsx',
      notifyError,
      save,
    });

    await download();

    expect(api.documentDownload).toHaveBeenCalledWith('42');
    expect(save).toHaveBeenCalledWith(expect.any(Blob), '用户数据.xlsx');
    expect(downloading.value).toBe(false);
  });

  it('回收站文档走回收站下载端点', async () => {
    const { download } = useDocumentDownload({
      api,
      documentId: () => '7',
      fileName: () => '旧文件.docx',
      fileSuffix: () => 'docx',
      notifyError,
      recycled: () => true,
      save,
    });

    await download();

    expect(api.documentRecycleDownload).toHaveBeenCalledWith('7');
    expect(save).toHaveBeenCalledWith(expect.any(Blob), '旧文件.docx');
  });

  it('匿名分享按分享码下载，不重复追加扩展名', async () => {
    const { download } = useDocumentDownload({
      api,
      fileName: () => '分享.pdf',
      fileSuffix: () => 'pdf',
      notifyError,
      password: () => '123456',
      save,
      shareCode: () => 'public-code',
    });

    await download();

    expect(api.documentPublicShareContent).toHaveBeenCalledWith({
      code: 'public-code',
      download: true,
      password: '123456',
    });
    expect(save).toHaveBeenCalledWith(expect.any(Blob), '分享.pdf');
  });

  it('缺少文档标识时提示且不请求接口', async () => {
    const { download } = useDocumentDownload({
      api,
      fileName: () => 'a.txt',
      notifyError,
      save,
    });

    await download();

    expect(api.documentDownload).not.toHaveBeenCalled();
    expect(notifyError).toHaveBeenCalledWith('缺少文档标识，无法下载');
  });

  it('下载失败时提示错误信息并复位 loading', async () => {
    api.documentDownload.mockRejectedValue(new Error('下载失败'));
    const { download, downloading } = useDocumentDownload({
      api,
      documentId: () => '1',
      fileName: () => 'a.txt',
      fileSuffix: () => 'txt',
      notifyError,
      save,
    });

    await download();

    expect(save).not.toHaveBeenCalled();
    expect(notifyError).toHaveBeenCalledWith('下载失败');
    expect(downloading.value).toBe(false);
  });
});
