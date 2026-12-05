<script setup lang="ts">
import DocumentBrowser from '../components/document-browser.vue';

defineOptions({ name: 'BizDocumentList' });
</script>

<template>
  <DocumentBrowser
    description="上传、管理您创建的文档；草稿仅您与授权人可见。"
    icon="icon-[lucide--file-text]"
    scope="mine"
    title="我的文档"
  />
</template>
