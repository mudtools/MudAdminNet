<script setup lang="ts">
import type { ConfigProviderProps } from 'antdv-next';

import type { MudThemeProviderProps } from './types';

import { computed } from 'vue';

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
</script>

<template>
  <ConfigProvider :locale="locale" :theme="tokenTheme" v-bind="otherProps">
    <App :message="{ maxCount: messageMaxCount }">
      <slot></slot>
    </App>
  </ConfigProvider>
</template>
