<script setup lang="ts">
import DocumentBrowser from '../components/document-browser.vue';

defineOptions({ name: 'BizDocumentRecent' });
</script>

<template>
  <DocumentBrowser
    :can-upload="false"
    description="您最近预览或下载过的文档，按访问时间倒序排列。"
    icon="icon-[lucide--history]"
    scope="recent"
    title="最近访问"
  />
</template>
