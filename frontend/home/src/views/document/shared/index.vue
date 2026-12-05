<script setup lang="ts">
import DocumentBrowser from '../components/document-browser.vue';

defineOptions({ name: 'BizDocumentShared' });
</script>

<template>
  <DocumentBrowser
    :can-upload="false"
    description="他人共享或部门范围内可查看的已发布文档。"
    icon="icon-[lucide--share-2]"
    scope="shared"
    title="共享给我"
  />
</template>
