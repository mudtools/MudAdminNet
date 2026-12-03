<script setup lang="ts">
import VueOfficePdf from '@vue-office/pdf';

defineOptions({ name: 'PdfRenderer' });
defineProps<{ src: string }>();
</script>

<template>
  <VueOfficePdf
    class="document-office-renderer block h-full min-h-[70vh] w-full"
    :src="src"
  />
</template>
