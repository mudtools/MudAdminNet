<script setup lang="ts">
import VueOfficePdf from '@vue-office/pdf';

defineOptions({ name: 'DocumentPdfRenderer' });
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
  <VueOfficePdf
    class="document-office-renderer block h-full w-full"
    :src="src"
    @error="handleError"
  />
</template>
