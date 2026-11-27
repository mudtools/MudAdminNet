import { theme as antdTheme } from 'antdv-next';
import { describe, expect, it } from 'vitest';

import { createAntdvTheme } from '../theme';

describe('createAntdvTheme', () => {
  it('浅色模式只使用 defaultAlgorithm', () => {
    const theme = createAntdvTheme({ isDark: false });

    expect(theme?.algorithm).toEqual([antdTheme.defaultAlgorithm]);
    expect(theme?.cssVar).toEqual({ key: 'ant' });
    expect(theme?.hashed).toBe(false);
    expect(theme?.components?.Form?.itemMarginBottom).toBe(16);
  });

  it('暗色模式使用 darkAlgorithm', () => {
    const theme = createAntdvTheme({ isDark: true });

    expect(theme?.algorithm).toEqual([antdTheme.darkAlgorithm]);
  });

  it('紧凑模式追加 compactAlgorithm，且排在其后', () => {
    const darkCompact = createAntdvTheme({ compact: true, isDark: true });

    expect(darkCompact?.algorithm).toEqual([
      antdTheme.darkAlgorithm,
      antdTheme.compactAlgorithm,
    ]);
  });

  it('透传种子 token', () => {
    const theme = createAntdvTheme({
      isDark: false,
      tokens: { borderRadius: 6, colorPrimary: '#1476ff' },
    });

    expect(theme?.token).toEqual({ borderRadius: 6, colorPrimary: '#1476ff' });
  });
});
