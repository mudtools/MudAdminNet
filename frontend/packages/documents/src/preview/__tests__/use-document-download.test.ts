import { ref } from 'vue';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import {
  normalizeDownloadName,
  useDocumentDownload,
} from '../use-document-download';

const api = vi.hoisted(() => ({
  documentDownload: vi.fn(),
  documentPublicShareContent: vi.fn(),
  documentRecycleDownload: vi.fn(),
}));

const save = vi.hoisted(() => vi.fn());
const notifyError = vi.hoisted(() => vi.fn());

interface Deferred<T> {
  promise: Promise<T>;
  resolve: (value: T) => void;
}

function deferred<T>(): Deferred<T> {
  let resolve!: (value: T) => void;
  const promise = new Promise<T>((res) => {
    resolve = res;
  });
  return { promise, resolve };
}

beforeEach(() => {
  vi.resetAllMocks();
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

  it('非 Error 拒绝时使用中文兜底文案', async () => {
    api.documentDownload.mockRejectedValue('raw-error');
    const { download } = useDocumentDownload({
      api,
      documentId: '1',
      notifyError,
      save,
    });

    await download();

    expect(notifyError).toHaveBeenCalledWith('文档下载失败');
    expect(save).not.toHaveBeenCalled();
  });

  it('下载进行中重复点击不会重复请求', async () => {
    const pending = deferred<Blob>();
    api.documentDownload.mockReturnValue(pending.promise);
    const { download, downloading } = useDocumentDownload({
      api,
      documentId: '1',
      fileName: '报告.pdf',
      save,
    });

    const first = download();
    expect(downloading.value).toBe(true);
    await download();
    expect(api.documentDownload).toHaveBeenCalledTimes(1);

    pending.resolve(new Blob(['done']));
    await first;
    expect(downloading.value).toBe(false);
    expect(save).toHaveBeenCalledTimes(1);
  });

  it('fileName 与 fileSuffix 变化后重新计算下载名', async () => {
    const fileName = ref('报告');
    const fileSuffix = ref<string | undefined>('xlsx');
    const { downloadName } = useDocumentDownload({
      api,
      documentId: '1',
      fileName,
      fileSuffix,
      save,
    });

    expect(downloadName.value).toBe('报告.xlsx');
    fileSuffix.value = 'pdf';
    expect(downloadName.value).toBe('报告.pdf');
    fileName.value = '新报告.pdf';
    expect(downloadName.value).toBe('新报告.pdf');
    fileName.value = '';
    expect(downloadName.value).toBe('document.pdf');
  });

  it('空分享码回落普通文档接口', async () => {
    const { download } = useDocumentDownload({
      api,
      documentId: '9',
      fileName: 'a.txt',
      save,
      shareCode: '',
    });

    await download();
    expect(api.documentDownload).toHaveBeenCalledWith('9');
  });
});

describe('normalizeDownloadName 边界', () => {
  it('补全或保留扩展名', () => {
    expect(normalizeDownloadName('用户数据', 'xlsx')).toBe('用户数据.xlsx');
    expect(normalizeDownloadName('旧文件.docx', 'docx')).toBe('旧文件.docx');
    expect(normalizeDownloadName('A.PDF', 'pdf')).toBe('A.PDF');
    expect(normalizeDownloadName('a.markdown', undefined)).toBe('a.markdown');
    expect(normalizeDownloadName('a', 'markdown')).toBe('a.markdown');
    expect(normalizeDownloadName('a', ' .PDF ')).toBe('a.pdf');
  });

  it('无后缀/无点号文件名不重复拼接', () => {
    expect(normalizeDownloadName('报告', undefined)).toBe('报告');
    expect(normalizeDownloadName('README', '')).toBe('README');
    expect(normalizeDownloadName(undefined, undefined)).toBe('document.bin');
    expect(normalizeDownloadName(undefined, '.xlsx')).toBe('document.xlsx');
    expect(normalizeDownloadName('  ', 'pdf')).toBe('document.pdf');
  });
});
