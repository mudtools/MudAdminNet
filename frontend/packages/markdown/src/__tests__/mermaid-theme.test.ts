import { afterEach, describe, expect, it, vi } from 'vitest';

import {
  resolveMermaidTheme,
  watchMermaidTheme,
} from '../core/mermaid/theme.js';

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

  it('显式指定 dark/light 时忽略 html.dark 类', () => {
    const root = document.createElement('div');
    root.style.backgroundColor = '#ffffff';
    mount(root);
    document.documentElement.classList.add('dark');

    const forcedLight = resolveMermaidTheme(root, 'light');
    expect(forcedLight.mode).toBe('light');
    expect(forcedLight.background).toBe('#ffffff');

    document.documentElement.classList.remove('dark');
    const forcedDark = resolveMermaidTheme(root, 'dark');
    expect(forcedDark.mode).toBe('dark');
  });

  it('解析 hsl/rgb 百分比与品牌主色变量，并在取色后清理探针', () => {
    const root = document.createElement('div');
    root.style.color = 'hsl(210 50% 40%)';
    mount(root);
    document.documentElement.style.setProperty(
      '--ant-color-primary',
      'rgb(1 2 3 / 80%)',
    );

    const theme = resolveMermaidTheme(root, 'light');

    expect(theme.textColor).toBe('#336699');
    expect(theme.primaryColor).toBe('#010203');
    expect(root.querySelector('span[aria-hidden="true"]')).toBeNull();
    expect(root.children).toHaveLength(0);
  });

  it('watchMermaidTheme 监听明暗变化并可取消订阅', async () => {
    const root = document.createElement('div');
    mount(root);
    const onChange = vi.fn();
    const unwatch = watchMermaidTheme(onChange, document);

    document.documentElement.classList.add('dark');
    await vi.waitFor(() => expect(onChange).toHaveBeenCalledTimes(1));

    unwatch();
    document.documentElement.classList.remove('dark');
    await new Promise((resolve) => setTimeout(resolve, 0));
    expect(onChange).toHaveBeenCalledTimes(1);
  });

  it('缺少 documentElement 时返回空清理函数', () => {
    vi.stubGlobal('document', { documentElement: null });
    try {
      const unwatch = watchMermaidTheme(() => {});
      expect(typeof unwatch).toBe('function');
      unwatch();
    } finally {
      vi.unstubAllGlobals();
    }
  });
});
