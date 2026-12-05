<script setup lang="ts">
import DocumentBrowser from '../components/document-browser.vue';

defineOptions({ name: 'BizDocumentFavorite' });
</script>

<template>
  <DocumentBrowser
    :can-upload="false"
    :description="$t('pages.home.document.page.favoriteDescription')"
    icon="icon-[lucide--star]"
    scope="favorite"
    :title="$t('pages.home.document.page.favoriteTitle')"
  />
</template>
