<script setup lang="ts">
import type { AiChatCitation } from '@mud/contracts/ai';

import { Icon } from '@/adapters/mobile-ui';
import MudSheet from '@/components/MudSheet.vue';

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
    title="引用片段"
    @update:model-value="emit('update:modelValue', $event)"
  >
    <div v-if="citation" class="ai-citation-detail">
      <p class="ai-citation-detail__meta">
        {{ citation.knowledgeName }} · {{ citation.fileName }} · 第
        {{ citation.chunkNo }} 段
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
          查看原文
        </button>
        <button
          class="ai-citation-detail__copy"
          type="button"
          @click="emit('copy')"
        >
          <Icon name="description" size="16" />
          复制片段
        </button>
      </div>
    </div>
  </MudSheet>
</template>
