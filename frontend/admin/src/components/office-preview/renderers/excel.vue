<script setup lang="ts">
import VueOfficeExcel from '@vue-office/excel';

import '@vue-office/excel/lib/v3/index.css';

defineOptions({ name: 'ExcelRenderer' });
defineProps<{ src: string }>();
</script>

<template>
  <VueOfficeExcel
    class="document-office-renderer block h-full min-h-[70vh] w-full"
    :options="{ showContextmenu: false }"
    :src="src"
  />
</template>
