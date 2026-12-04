<script setup lang="ts">
import DocumentBrowser from '../components/document-browser.vue';

defineOptions({ name: 'BizDocumentFavorite' });
</script>

<template>
  <DocumentBrowser
    :can-upload="false"
    description="您收藏的文档，可随时取消收藏。"
    icon="icon-[lucide--star]"
    scope="favorite"
    title="我的收藏"
  />
</template>
