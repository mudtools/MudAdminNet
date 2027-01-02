import { mount } from '@vue/test-utils';
import { nextTick, reactive } from 'vue';

import { usePreferences } from '@mud/core/preferences';
import { theme as antdTheme, ConfigProvider } from 'antdv-next';
import antdEnLocale from 'antdv-next/locale/en_US';
import antdZhLocale from 'antdv-next/locale/zh_CN';
import { beforeEach, describe, expect, it, vi } from 'vitest';

import { createAntdvTheme, syncAntdColorVarsToRoot } from '../theme';
import MudThemeProvider from '../theme-provider.vue';
import { useAntdvNextTokens } from '../use-antdv-tokens';

const mocks = vi.hoisted(() => ({
  isDark: { value: false },
  preferences: {
    app: { compact: false },
    theme: {
      borderRadius: 8,
      colorError: '#ff4d4f',
      colorPrimary: '#1677ff',
      colorSuccess: '#52c41a',
      colorWarning: '#faad14',
      uiStyle: 'chrome',
    },
  },
}));

vi.mock('@mud/core/preferences', async () => {
  const { reactive, ref } = await import('vue');
  const isDark = ref(false);
  mocks.isDark = isDark;
  return {
    usePreferences: vi.fn(() => ({
      isDark,
      preferences: reactive(mocks.preferences),
    })),
  };
});

beforeEach(() => {
  mocks.isDark.value = false;
  mocks.preferences.theme = {
    borderRadius: 8,
    colorError: '#ff4d4f',
    colorPrimary: '#1677ff',
    colorSuccess: '#52c41a',
    colorWarning: '#faad14',
    uiStyle: 'chrome',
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
  it('输出偏好中的种子色、风格圆角与弹层层级', () => {
    const { tokens } = useAntdvNextTokens();

    expect(tokens.value).toEqual({
      borderRadius: 10,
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

  it('界面风格切换后圆角按风格派生', () => {
    const localPreferences = reactive({
      app: { compact: false },
      theme: {
        borderRadius: 8,
        colorError: '#ff4d4f',
        colorPrimary: '#1677ff',
        colorSuccess: '#52c41a',
        colorWarning: '#faad14',
        uiStyle: 'chrome',
      },
    });
    vi.mocked(usePreferences).mockImplementation(
      () =>
        ({
          isDark: mocks.isDark,
          preferences: localPreferences,
        }) as unknown as ReturnType<typeof usePreferences>,
    );

    const { tokens } = useAntdvNextTokens();

    const cases: Array<[string, number]> = [
      ['chrome', 10],
      ['plain', 0],
      ['card', 9],
      ['brisk', 4],
    ];

    for (const [uiStyle, radius] of cases) {
      localPreferences.theme.uiStyle =
        uiStyle as (typeof localPreferences.theme)['uiStyle'];
      expect(tokens.value.borderRadius).toBe(radius);
    }
  });
});

describe('syncAntdColorVarsToRoot', () => {
  it('把 .ant 作用域的色阶写入根节点，并移除作用域内已失效的变量', () => {
    const scope = document.createElement('div');
    scope.style.setProperty('--ant-color-primary', '#a70089');
    scope.style.setProperty('--ant-color-primary-hover', '#b31d92');
    document.body.append(scope);

    const root = document.createElement('div');
    root.style.setProperty('--ant-color-primary-bg', '#eeeeee');

    syncAntdColorVarsToRoot(scope, root);

    expect(root.style.getPropertyValue('--ant-color-primary')).toBe('#a70089');
    expect(root.style.getPropertyValue('--ant-color-primary-hover')).toBe(
      '#b31d92',
    );
    expect(root.style.getPropertyValue('--ant-color-primary-bg')).toBe('');

    scope.remove();
  });

  it('作用域元素为空时不写入根节点', () => {
    const root = document.createElement('div');

    syncAntdColorVarsToRoot(undefined, root);

    expect(root.style.length).toBe(0);
  });
});

describe('MudThemeProvider', () => {
  it('把同一份主题同步给 antd 静态方法，随明暗模式更新', async () => {
    const configSpy = vi
      .spyOn(ConfigProvider, 'config')
      .mockImplementation(() => {});

    const wrapper = mount(MudThemeProvider, {
      slots: { default: '<div>内容</div>' },
    });
    const themeOf = (index: number) => {
      const config = configSpy.mock.calls.at(index)?.[0];
      return config?.theme as undefined | { algorithm?: unknown[] };
    };

    expect(themeOf(0)?.algorithm).toEqual([antdTheme.defaultAlgorithm]);

    mocks.isDark.value = true;
    await nextTick();

    expect(themeOf(-1)?.algorithm).toEqual([antdTheme.darkAlgorithm]);

    wrapper.unmount();
    configSpy.mockRestore();
  });

  it('把语言同步给 antd 静态方法，静态弹窗按钮随语言切换', async () => {
    const configSpy = vi
      .spyOn(ConfigProvider, 'config')
      .mockImplementation(() => {});

    const wrapper = mount(MudThemeProvider, {
      props: { locale: antdZhLocale },
      slots: { default: '<div>内容</div>' },
    });

    expect(configSpy.mock.calls.at(-1)?.[0]?.locale).toBe(antdZhLocale);

    await wrapper.setProps({ locale: antdEnLocale });
    await nextTick();

    expect(configSpy.mock.calls.at(-1)?.[0]?.locale).toBe(antdEnLocale);

    wrapper.unmount();
    configSpy.mockRestore();
  });
});
