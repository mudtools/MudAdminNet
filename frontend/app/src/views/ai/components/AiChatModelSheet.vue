<script setup lang="ts">
import type { AiModelOption } from '@mud/contracts/ai';

import MudSheet from '@/components/MudSheet.vue';
import { $t as t } from '@/locales';

defineProps<{
  activeModelKey?: null | string;
  models: AiModelOption[];
  modelValue: boolean;
}>();

const emit = defineEmits<{
  select: [modelKey: string];
  'update:modelValue': [value: boolean];
}>();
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
        :class="{ 'is-active': model.modelKey === activeModelKey }"
        type="button"
        @click="emit('select', model.modelKey)"
      >
        <span class="ai-option__name">{{ model.displayName }}</span>
        <span v-if="model.supportsVision" class="ai-option__tag">{{
          t('pages.app.ai.model.visionTag')
        }}</span>
      </button>
    </div>
  </MudSheet>
</template>
