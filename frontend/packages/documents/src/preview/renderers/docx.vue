<script setup lang="ts">
import VueOfficeDocx from '@vue-office/docx';

import '@vue-office/docx/lib/v3/index.css';

defineOptions({ name: 'DocumentDocxRenderer' });
defineProps<{ fileName?: string; src: string }>();
</script>

<template>
  <VueOfficeDocx
    class="document-office-renderer block h-full w-full overflow-auto"
    :src="src"
  />
</template>
