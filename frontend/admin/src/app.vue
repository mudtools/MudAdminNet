<script lang="ts" setup>
import { antdLocale } from '@/locales';
import { MudThemeProvider, PopupContext } from '@mud/ui/theme';
import { Spin } from 'antdv-next';
import { storeToRefs } from 'pinia';

import { useGlobalLoadingStore } from './stores/loading';

defineOptions({ name: 'App' });

const loadingStore = useGlobalLoadingStore();
const { globalLoading } = storeToRefs(loadingStore);
</script>

<template>
  <MudThemeProvider :locale="antdLocale">
    <RouterView />
    <PopupContext />
    <!-- 全局 loading 遮罩 -->
    <Spin
      :fullscreen="true"
      :spinning="globalLoading"
      :delay="300"
      size="large"
    />
  </MudThemeProvider>
</template>
