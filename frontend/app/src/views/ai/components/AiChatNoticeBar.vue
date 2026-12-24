<script setup lang="ts">
import { $t as t } from '@/locales';

defineOptions({ name: 'AiChatNoticeBar' });

withDefaults(
  defineProps<{
    error?: null | string;
    notice?: null | string;
    online?: boolean;
    phase?: null | string;
    streaming?: boolean;
  }>(),
  {
    online: true,
    streaming: false,
    notice: null,
    error: null,
    phase: null,
  },
);
</script>

<template>
  <p v-if="!online" class="ai-notice ai-notice--warning">
    {{ t('pages.app.ai.offlineNotice') }}
  </p>
  <p v-if="notice" class="ai-notice">{{ notice }}</p>
  <p v-if="error" class="ai-notice ai-notice--error">{{ error }}</p>
  <p
    v-if="streaming && !notice && !error && phase"
    class="ai-notice ai-notice--phase"
  >
    {{ phase }}
  </p>
</template>
