import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import { saveBlobFile } from '../save-blob';

const mocks = vi.hoisted(() => ({
  createObjectURL: vi.fn(),
  revokeObjectURL: vi.fn(),
}));

describe('保存 Blob 文件', () => {
  beforeEach(() => {
    vi.useFakeTimers();
    vi.stubGlobal('URL', {
      ...URL,
      createObjectURL: mocks.createObjectURL,
      revokeObjectURL: mocks.revokeObjectURL,
    });
    vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(() => {});
  });

  afterEach(() => {
    vi.restoreAllMocks();
    vi.unstubAllGlobals();
    vi.useRealTimers();
  });

  it('创建对象 URL、派发下载并在延迟后释放', () => {
    mocks.createObjectURL.mockReturnValue('blob:mock-url');

    saveBlobFile(new Blob(['内容']), '报告.pdf');

    expect(mocks.createObjectURL).toHaveBeenCalledTimes(1);
    expect(HTMLAnchorElement.prototype.click).toHaveBeenCalledTimes(1);
    expect(mocks.revokeObjectURL).not.toHaveBeenCalled();
    expect(document.querySelector('a')).toBeNull();

    vi.advanceTimersByTime(999);
    expect(mocks.revokeObjectURL).not.toHaveBeenCalled();
    vi.advanceTimersByTime(1);

    expect(mocks.revokeObjectURL).toHaveBeenCalledWith('blob:mock-url');
  });

  it('点击抛错时仍移除锚点并释放对象 URL', () => {
    mocks.createObjectURL.mockReturnValue('blob:mock-url');
    vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(() => {
      throw new Error('click failed');
    });

    expect(() => saveBlobFile(new Blob(['x']), 'a.txt')).toThrow(
      'click failed',
    );
    expect(document.querySelector('a')).toBeNull();
    vi.advanceTimersByTime(1000);
    expect(mocks.revokeObjectURL).toHaveBeenCalledWith('blob:mock-url');
  });
});
