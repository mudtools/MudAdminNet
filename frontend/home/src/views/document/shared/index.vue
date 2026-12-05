<script setup lang="ts">
import DocumentBrowser from '../components/document-browser.vue';

defineOptions({ name: 'BizDocumentShared' });
</script>

<template>
  <DocumentBrowser
    :can-upload="false"
    :description="$t('pages.home.document.page.sharedDescription')"
    icon="icon-[lucide--share-2]"
    scope="shared"
    :title="$t('pages.home.document.page.sharedTitle')"
  />
</template>
