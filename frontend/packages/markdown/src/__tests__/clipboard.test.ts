import { afterEach, describe, expect, it, vi } from 'vitest';

import { copyText } from '../core/clipboard.js';

const originalExecCommand = document.execCommand;

afterEach(() => {
  vi.unstubAllGlobals();
  if (originalExecCommand) {
    document.execCommand = originalExecCommand;
  } else {
    Reflect.deleteProperty(document, 'execCommand');
  }
  document.body.innerHTML = '';
});

describe('copyText', () => {
  it('优先使用 Clipboard API', async () => {
    const writeText = vi.fn().mockResolvedValue(undefined);
    vi.stubGlobal('navigator', { clipboard: { writeText } });

    await copyText('hello');

    expect(writeText).toHaveBeenCalledWith('hello');
    expect(document.querySelector('textarea')).toBeNull();
  });

  it('Clipboard API 失败后回落到 execCommand 并清理临时节点', async () => {
    const writeText = vi.fn().mockRejectedValue(new Error('权限被拒'));
    vi.stubGlobal('navigator', { clipboard: { writeText } });
    const execCommand = vi.fn().mockReturnValue(true);
    document.execCommand = execCommand;

    await copyText('hello');

    expect(writeText).toHaveBeenCalledWith('hello');
    expect(execCommand).toHaveBeenCalledWith('copy');
    expect(document.querySelector('textarea')).toBeNull();
  });

  it('无 Clipboard API 时直接走 execCommand', async () => {
    vi.stubGlobal('navigator', {});
    const execCommand = vi.fn().mockReturnValue(true);
    document.execCommand = execCommand;

    await copyText('hello');

    expect(execCommand).toHaveBeenCalledWith('copy');
    expect(document.querySelector('textarea')).toBeNull();
  });

  it('两条路径都失败时抛错并清理临时节点', async () => {
    const writeText = vi.fn().mockRejectedValue(new Error('权限被拒'));
    vi.stubGlobal('navigator', { clipboard: { writeText } });
    document.execCommand = vi.fn().mockReturnValue(false);

    await expect(copyText('hello')).rejects.toThrow('当前环境不支持复制');
    expect(document.querySelector('textarea')).toBeNull();
  });

  it('execCommand 抛错时仍移除临时节点并向上抛错', async () => {
    vi.stubGlobal('navigator', {});
    document.execCommand = vi.fn(() => {
      throw new Error('not supported');
    });

    await expect(copyText('hello')).rejects.toThrow('not supported');
    expect(document.querySelector('textarea')).toBeNull();
  });
});
