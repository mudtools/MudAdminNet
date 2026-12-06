import { afterEach, describe, expect, it, vi } from 'vitest';

import { decorateMarkdownDom } from '../core/dom.js';

function createRoot() {
  const root = document.createElement('div');
  root.innerHTML = [
    '<pre><code>const a = 1;</code></pre>',
    '<table><tbody><tr><td>1</td></tr></tbody></table>',
  ].join('');
  return root;
}

afterEach(() => {
  vi.restoreAllMocks();
});

describe('decorateMarkdownDom', () => {
  it('给代码块补复制按钮、给表格补滚动容器，且重复调用幂等', () => {
    const root = createRoot();

    decorateMarkdownDom(root);
    decorateMarkdownDom(root);

    expect(root.querySelectorAll('.mud-md-copy')).toHaveLength(1);
    expect(root.querySelectorAll('.mud-md-table-wrap')).toHaveLength(1);
    expect(
      root
        .querySelector('table')
        ?.parentElement?.classList.contains('mud-md-table-wrap'),
    ).toBe(true);
  });

  it('点击复制按钮写入代码内容并给出反馈', async () => {
    const writeText = vi.fn().mockResolvedValue(undefined);
    Object.defineProperty(navigator, 'clipboard', {
      configurable: true,
      value: { writeText },
    });
    const root = createRoot();
    decorateMarkdownDom(root);

    const button = root.querySelector<HTMLButtonElement>('.mud-md-copy');
    button?.click();

    await vi.waitFor(() =>
      expect(writeText).toHaveBeenCalledWith('const a = 1;'),
    );
    await vi.waitFor(() => expect(button?.textContent).toBe('已复制'));
  });
});
