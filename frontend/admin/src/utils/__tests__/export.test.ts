import { beforeEach, describe, expect, it, vi } from 'vitest';

import { useBlobExport } from '../file/export';

const harness = vi.hoisted(() => ({
  downloadByData: vi.fn(),
  send: vi.fn(),
}));

vi.mock('alova/client', () => ({
  useRequest: () => ({ abort: vi.fn(), send: harness.send }),
}));

vi.mock('../file/download', () => ({
  downloadByData: harness.downloadByData,
}));

describe('useBlobExport', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    (window as any).message = {
      error: vi.fn(),
      info: vi.fn(),
      loading: vi.fn(() => vi.fn()),
    };
  });

  it('接口只返回 Blob 时使用自带 .xlsx 后缀的回退文件名', async () => {
    const blob = new Blob(['xlsx']);
    harness.send.mockResolvedValueOnce(blob);

    const { exportBlob } = useBlobExport(vi.fn());
    await exportBlob({ fileName: '部门导入模板.xlsx' });

    expect(harness.downloadByData).toHaveBeenCalledWith(
      blob,
      '部门导入模板.xlsx',
    );
  });

  it('原生响应优先取 Content-Disposition 文件名，兼容 AxiosHeaders.get 与普通对象', async () => {
    const blob = new Blob(['xlsx']);
    const { exportBlob } = useBlobExport(vi.fn());

    harness.send.mockResolvedValueOnce({
      data: blob,
      headers: {
        get: (name: string) =>
          name === 'content-disposition'
            ? `attachment; filename*=UTF-8''${encodeURIComponent('部门导入模板_20261223.xlsx')}`
            : undefined,
      },
    });
    await exportBlob({ fileName: '部门导入模板.xlsx' });

    harness.send.mockResolvedValueOnce({
      data: blob,
      headers: {
        'content-disposition': 'attachment; filename="category_template.xlsx"',
      },
    });
    await exportBlob({ fileName: '分类导入模板.xlsx' });

    expect(harness.downloadByData).toHaveBeenNthCalledWith(
      1,
      blob,
      '部门导入模板_20261223.xlsx',
    );
    const consoleError = vi
      .spyOn(console, 'error')
      .mockImplementation(() => undefined);

    // 取消导出：请求层已由「已取消」提示收尾，不得再弹导出失败
    harness.send.mockRejectedValueOnce(
      Object.assign(new Error('canceled'), {
        __CANCEL__: true,
        isAxiosError: true,
      }),
    );
    const { exportBlob: exportWithError } = useBlobExport(vi.fn());
    await exportWithError({ fileName: '部门导入模板.xlsx' });
    expect((window as any).message.error).not.toHaveBeenCalled();

    // 本地异常（非请求层来源）仍给出失败提示
    harness.send.mockRejectedValueOnce(new Error('blob broken'));
    await exportWithError({ fileName: '部门导入模板.xlsx' });
    expect((window as any).message.error).toHaveBeenCalledTimes(1);
    consoleError.mockRestore();
  });
});
