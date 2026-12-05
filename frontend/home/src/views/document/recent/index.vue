<script setup lang="ts">
import DocumentBrowser from '../components/document-browser.vue';

defineOptions({ name: 'BizDocumentRecent' });
</script>

<template>
  <DocumentBrowser
    :can-upload="false"
    :description="$t('pages.home.document.page.recentDescription')"
    icon="icon-[lucide--history]"
    scope="recent"
    :title="$t('pages.home.document.page.recentTitle')"
  />
</template>
