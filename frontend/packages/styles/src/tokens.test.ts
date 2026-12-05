import { describe, expect, it } from 'vitest';

import packageJson from '../package.json';
import { brandTokens } from './theme';
import themeSource from './theme.ts?raw';

import themeCss from './design/theme.css?raw';
import mobileCss from './mobile.css?raw';
import tokensDarkCss from './tokens-dark.css?raw';
import tokensCss from './tokens.css?raw';

describe('共享品牌令牌', () => {
  it('样式桶入口保留副作用，避免生产构建摇树丢失全局 CSS', () => {
    expect(packageJson.sideEffects).toEqual(
      expect.arrayContaining([
        './src/index.ts',
        './src/design/index.ts',
        './src/design/design-tokens/index.ts',
      ]),
    );
  });

  it('Tailwind 显式扫描应用目录之外的共享包', () => {
    expect(themeCss).toContain("@source '../../../shell/src';");
    expect(themeCss).toContain("@source '../../../ui/src';");
    expect(themeCss).toContain("@source '../../../workflow/src';");
  });

  it('颜色字面量只存在于 tokens.css，TS 从同一 CSS 解析', () => {
    expect(tokensCss.match(/#1677ff/g)).toHaveLength(1);
    expect(themeSource).not.toMatch(/#[\da-f]{3,8}/i);
    expect(brandTokens.primary).toBe('#1677ff');
    expect(brandTokens.primaryHover).toBe('#4096ff');
    expect(brandTokens.gradientEnd).toBe('#4c8dff');
    expect(brandTokens.surface).toBe('#fff');
  });

  it('图表与状态调色板保持原有顺序', () => {
    expect(brandTokens.chartPalette).toEqual([
      '#1677ff',
      '#52c41a',
      '#faad14',
      '#ff4d4f',
      '#722ed1',
      '#13c2c2',
      '#8c8c8c',
    ]);
    expect(brandTokens.statusPalette).toEqual([
      '#1677ff',
      '#faad14',
      '#ff4d4f',
      '#722ed1',
      '#52c41a',
      '#13c2c2',
      '#8c8c8c',
    ]);
  });

  it('Vant 映射无颜色 fallback，并在默认主题之后保持优先级', () => {
    expect(mobileCss).toContain('html:root');
    expect(mobileCss).toContain(
      '--van-primary-color: var(--mud-color-primary);',
    );
    expect(mobileCss).toContain(
      '--van-button-small-height: var(--mud-mobile-touch-target);',
    );
    expect(mobileCss).not.toMatch(/var\(--mud-[\w-]+,\s*#/);
  });

  it('暗色令牌只由移动端入口引入，并同时命中 dark 与 van-theme-dark', () => {
    expect(mobileCss).toContain("@import './tokens-dark.css';");
    expect(tokensDarkCss).toContain('html:root.dark');
    expect(tokensDarkCss).toContain('html:root.van-theme-dark');
    expect(tokensDarkCss).toContain('color-scheme: dark;');
    // 暗色不得覆盖品牌种子色本身，避免与 app 侧实时皮肤写入互相打架
    expect(tokensDarkCss).not.toMatch(/--mud-color-primary:/);
  });

  it('排版与间距阶梯齐备，移动端不再各页自造数值', () => {
    for (const token of [
      '--mud-font-size-xs',
      '--mud-font-size-sm',
      '--mud-font-size-medium',
      '--mud-font-size-lg',
      '--mud-font-size-xl',
      '--mud-font-size-2xl',
      '--mud-font-size-3xl',
      '--mud-space-1',
      '--mud-space-2',
      '--mud-space-3',
      '--mud-space-4',
      '--mud-space-5',
      '--mud-space-6',
      '--mud-space-7',
      '--mud-space-8',
      '--mud-radius-sm',
      '--mud-radius-md',
      '--mud-radius-lg',
      '--mud-radius-xl',
      '--mud-radius-full',
      '--mud-shadow-sm',
      '--mud-shadow-md',
      '--mud-shadow-lg',
      '--mud-duration-base',
      '--mud-z-tabbar',
    ]) {
      expect(tokensCss).toContain(`${token}:`);
    }
  });
});
