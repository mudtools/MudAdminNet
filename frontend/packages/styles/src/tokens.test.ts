import { describe, expect, it } from 'vitest';

import { brandTokens } from './theme';
import themeSource from './theme.ts?raw';

import mobileCss from './mobile.css?raw';
import tokensCss from './tokens.css?raw';

describe('共享品牌令牌', () => {
  it('颜色字面量只存在于 tokens.css，TS 从同一 CSS 解析', () => {
    expect(tokensCss.match(/#1677ff/g)).toHaveLength(1);
    expect(themeSource).not.toMatch(/#[\da-f]{3,8}/i);
    expect(brandTokens.primary).toBe('#1677ff');
    expect(brandTokens.primaryHover).toBe('#4096ff');
    expect(brandTokens.gradientEnd).toBe('#4c8dff');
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
});
