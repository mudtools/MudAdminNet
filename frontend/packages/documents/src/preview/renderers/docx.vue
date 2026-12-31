<script setup lang="ts">
import VueOfficeDocx from '@vue-office/docx';

import '@vue-office/docx/lib/v3/index.css';

defineOptions({ name: 'DocumentDocxRenderer' });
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
  <VueOfficeDocx
    class="document-office-renderer block h-full w-full overflow-auto"
    :src="src"
    @error="handleError"
  />
</template>
