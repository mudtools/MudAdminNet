<script setup lang="ts">
import type { ConfigProviderProps } from 'antdv-next';

import type { MudThemeProviderProps } from './types';

import { computed, watchEffect } from 'vue';

import { usePreferences } from '@mud/core/preferences';
import { App, ConfigProvider } from 'antdv-next';

import { createAntdvTheme } from './theme';
import { useAntdvNextTokens } from './use-antdv-tokens';

defineOptions({
  name: 'MudThemeProvider',
});

const props = withDefaults(defineProps<MudThemeProviderProps>(), {
  drawerMaskBlur: false,
  locale: undefined,
  messageMaxCount: 1,
  modalMaskBlur: false,
});

const { isDark, preferences } = usePreferences();
const { tokens } = useAntdvNextTokens();

const tokenTheme = computed<ConfigProviderProps['theme']>(() =>
  createAntdvTheme({
    compact: preferences.app.compact,
    isDark: isDark.value,
    tokens: tokens.value,
  }),
);

const otherProps = computed<Omit<ConfigProviderProps, 'locale' | 'theme'>>(
  () => ({
    drawer: { mask: { blur: props.drawerMaskBlur } },
    modal: { mask: { blur: props.modalMaskBlur } },
  }),
);

/**
 * 静态方法（`message` / `Modal` / `notification` 的模块级 API）不经过组件树，
 * 拿不到这里 `ConfigProvider` 的上下文，默认按浅色主题、英文文案渲染。
 * 把同一份主题与语言写进全局配置，静态调用也能跟随明暗模式、主题色与当前语言，
 * 并避免同一组件的两套变量作用域互相覆盖。
 * @see https://ant.design/components/config-provider-cn#configproviderconfig
 */
watchEffect(() => {
  ConfigProvider.config({ locale: props.locale, theme: tokenTheme.value });
});
</script>

<template>
  <ConfigProvider :locale="locale" :theme="tokenTheme" v-bind="otherProps">
    <App :message="{ maxCount: messageMaxCount }">
      <slot></slot>
    </App>
  </ConfigProvider>
</template>
