<script setup lang="ts">
import VueOfficePdf from '@vue-office/pdf';

defineOptions({ name: 'DocumentPdfRenderer' });
defineProps<{ fileName?: string; src: string }>();
</script>

<template>
  <VueOfficePdf
    class="document-office-renderer block h-full w-full"
    :src="src"
  />
</template>
