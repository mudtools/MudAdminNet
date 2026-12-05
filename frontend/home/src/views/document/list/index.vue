<script setup lang="ts">
import DocumentBrowser from '../components/document-browser.vue';

defineOptions({ name: 'BizDocumentList' });
</script>

<template>
  <DocumentBrowser
    :description="$t('pages.home.document.page.listDescription')"
    icon="icon-[lucide--file-text]"
    scope="mine"
    :title="$t('pages.home.document.page.listTitle')"
  />
</template>
