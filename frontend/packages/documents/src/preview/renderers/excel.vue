<script setup lang="ts">
import VueOfficeExcel from '@vue-office/excel';

import '@vue-office/excel/lib/v3/index.css';

defineOptions({ name: 'DocumentExcelRenderer' });
defineProps<{ fileName?: string; src: string }>();
</script>

<template>
  <VueOfficeExcel
    class="document-office-renderer block h-full w-full"
    :options="{ showContextmenu: false }"
    :src="src"
  />
</template>
