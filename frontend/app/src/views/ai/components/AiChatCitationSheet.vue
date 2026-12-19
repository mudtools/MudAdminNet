<script setup lang="ts">
import type { AiChatCitation } from '@mud/contracts/ai';

import { Icon } from '@/adapters/mobile-ui';
import MudSheet from '@/components/MudSheet.vue';
import { $t as t } from '@/locales';

defineProps<{
  canReadKnowledge: boolean;
  citation?: AiChatCitation | null;
  modelValue: boolean;
}>();

const emit = defineEmits<{
  copy: [];
  openSource: [];
  'update:modelValue': [value: boolean];
}>();
</script>

<template>
  <MudSheet
    :model-value="modelValue"
    :title="t('pages.app.ai.citation.title')"
    @update:model-value="emit('update:modelValue', $event)"
  >
    <div v-if="citation" class="ai-citation-detail">
      <p class="ai-citation-detail__meta">
        {{
          t('pages.app.ai.citation.meta', {
            chunk: citation.chunkNo,
            file: citation.fileName,
            knowledge: citation.knowledgeName,
          })
        }}
      </p>
      <p class="ai-citation-detail__snippet">{{ citation.snippet }}</p>
      <div class="ai-citation-detail__actions">
        <button
          v-if="canReadKnowledge"
          class="ai-citation-detail__copy"
          type="button"
          @click="emit('openSource')"
        >
          <Icon name="link-o" size="16" />
          {{ t('pages.app.ai.citation.openSource') }}
        </button>
        <button
          class="ai-citation-detail__copy"
          type="button"
          @click="emit('copy')"
        >
          <Icon name="description" size="16" />
          {{ t('pages.app.ai.citation.copySnippet') }}
        </button>
      </div>
    </div>
  </MudSheet>
</template>
