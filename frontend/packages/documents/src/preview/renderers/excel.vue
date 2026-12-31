<script setup lang="ts">
import VueOfficeExcel from '@vue-office/excel';

import '@vue-office/excel/lib/v3/index.css';

defineOptions({ name: 'DocumentExcelRenderer' });
defineProps<{ fileName?: string; src: string }>();
const emit = defineEmits<{ error: [message: string] }>();

function handleError(caught: unknown) {
  emit(
    'error',
    caught instanceof Error && caught.message ? caught.message : '文档渲染失败',
  );
}
</script>

<template>
  <VueOfficeExcel
    class="document-office-renderer block h-full w-full"
    :options="{ showContextmenu: false }"
    :src="src"
    @error="handleError"
  />
</template>
