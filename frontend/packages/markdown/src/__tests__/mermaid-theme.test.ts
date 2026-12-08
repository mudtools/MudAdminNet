import { afterEach, describe, expect, it } from 'vitest';

import { resolveMermaidTheme } from '../core/mermaid/theme.js';

function mount(host: HTMLElement) {
  document.body.append(host);
  return host;
}

afterEach(() => {
  document.body.innerHTML = '';
  document.body.removeAttribute('style');
  document.documentElement.className = '';
  document.documentElement.removeAttribute('style');
});

describe('Mermaid 主题解析', () => {
  it('半透明叠层不作为画布底色，继续向上找实色', () => {
    const shell = document.createElement('div');
    shell.style.backgroundColor = 'rgba(255, 255, 255, 0.06)';
    const root = document.createElement('div');
    shell.append(root);
    mount(shell);
    document.body.style.backgroundColor = '#1d1f24';
    document.documentElement.classList.add('dark');

    const theme = resolveMermaidTheme(root);
    expect(theme.mode).toBe('dark');
    expect(theme.background).toBe('#1d1f24');
  });

  it('亮模式下取到纯黑底色判定为不可信，整套回退浅色常量', () => {
    const root = document.createElement('div');
    root.style.backgroundColor = '#000000';
    mount(root);

    const theme = resolveMermaidTheme(root);
    expect(theme.mode).toBe('light');
    expect(theme.background).toBe('#ffffff');
    expect(theme.textColor).toBe('#1f2937');
    expect(theme.lineColor).toBe('#e5e7eb');
  });

  it('暗模式下取到纯白底色判定为不可信，整套回退深色常量', () => {
    const root = document.createElement('div');
    root.style.backgroundColor = '#ffffff';
    mount(root);
    document.documentElement.classList.add('dark');

    const theme = resolveMermaidTheme(root);
    expect(theme.mode).toBe('dark');
    expect(theme.background).toBe('#111827');
    expect(theme.textColor).toBe('#e5e7eb');
    expect(theme.lineColor).toBe('#374151');
  });

  it('完全透明背景视为无颜色', () => {
    const root = document.createElement('div');
    root.style.backgroundColor = 'rgba(0, 0, 0, 0)';
    mount(root);

    const theme = resolveMermaidTheme(root);
    expect(theme.background).toBe('#ffffff');
  });
});
