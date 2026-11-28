import { theme as antdTheme } from 'antdv-next';
import { beforeEach, describe, expect, it, vi } from 'vitest';

import { createAntdvTheme } from '../theme';
import { useAntdvNextTokens } from '../use-antdv-tokens';

const mocks = vi.hoisted(() => ({
  preferences: {
    theme: {
      borderRadius: 8,
      colorError: '#ff4d4f',
      colorPrimary: '#1677ff',
      colorSuccess: '#52c41a',
      colorWarning: '#faad14',
    },
  },
}));

vi.mock('@mud/core/preferences', async () => {
  const { reactive } = await import('vue');
  return {
    usePreferences: () => ({ preferences: reactive(mocks.preferences) }),
  };
});

beforeEach(() => {
  mocks.preferences.theme = {
    borderRadius: 8,
    colorError: '#ff4d4f',
    colorPrimary: '#1677ff',
    colorSuccess: '#52c41a',
    colorWarning: '#faad14',
  };
});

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

describe('useAntdvNextTokens', () => {
  it('输出偏好中的种子色、圆角与弹层层级', () => {
    const { tokens } = useAntdvNextTokens();

    expect(tokens.value).toEqual({
      borderRadius: 8,
      colorError: '#ff4d4f',
      colorInfo: '#1677ff',
      colorPrimary: '#1677ff',
      colorSuccess: '#52c41a',
      colorWarning: '#faad14',
      zIndexPopupBase: 2000,
    });
  });

  it('偏好种子色变化后同步更新 token', () => {
    const { tokens } = useAntdvNextTokens();

    mocks.preferences.theme.colorPrimary = '#722ed1';

    expect(tokens.value.colorPrimary).toBe('#722ed1');
    expect(tokens.value.colorInfo).toBe('#722ed1');
  });
});
