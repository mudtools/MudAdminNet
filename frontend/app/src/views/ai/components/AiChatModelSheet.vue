<script setup lang="ts">
import type { AiModelChoiceItem } from '@mud/core/ai';

import MudSheet from '@/components/MudSheet.vue';
import { $t as t } from '@/locales';

defineProps<{
  activeModelKey?: null | string;
  models: AiModelChoiceItem[];
  modelValue: boolean;
}>();

const emit = defineEmits<{
  select: [modelKey: string];
  'update:modelValue': [value: boolean];
}>();

function sourceLabel(source: AiModelChoiceItem['source']) {
  if (source === 'agent') {
    return t('pages.app.ai.model.sourceAgent');
  }
  if (source === 'user') {
    return t('pages.app.ai.model.sourceUser');
  }
  if (source === 'system') {
    return t('pages.app.ai.model.sourceSystem');
  }
  return '';
}
</script>

<template>
  <MudSheet
    :model-value="modelValue"
    :title="t('pages.app.ai.model.title')"
    @update:model-value="emit('update:modelValue', $event)"
  >
    <div class="ai-options">
      <button
        v-for="model in models"
        :key="model.modelKey"
        class="ai-option"
        :class="{
          'is-active': model.modelKey === activeModelKey,
          'is-disabled': model.disabled,
        }"
        :disabled="model.disabled"
        type="button"
        @click="!model.disabled && emit('select', model.modelKey)"
      >
        <span class="ai-option__name">{{ model.displayName }}</span>
        <span v-if="sourceLabel(model.source)" class="ai-option__tag">{{
          sourceLabel(model.source)
        }}</span>
        <span v-if="model.supportsVision" class="ai-option__tag">{{
          t('pages.app.ai.model.visionTag')
        }}</span>
        <span
          v-if="model.blockedReason === 'no-tools'"
          class="ai-option__tag ai-option__tag--warn"
          >{{ t('pages.app.ai.model.unsupportedTools') }}</span
        >
      </button>
    </div>
  </MudSheet>
</template>
