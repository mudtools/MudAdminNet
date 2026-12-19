<script setup lang="ts">
import { computed } from 'vue';

import MudSheet from '@/components/MudSheet.vue';
import { $t as t } from '@/locales';

const props = defineProps<{
  busy: boolean;
  format: 'docx' | 'xlsx';
  modelValue: boolean;
  tableCount: number;
  title: string;
}>();

const emit = defineEmits<{
  submit: [];
  'update:format': [value: 'docx' | 'xlsx'];
  'update:modelValue': [value: boolean];
  'update:title': [value: string];
}>();

const hint = computed(() =>
  props.tableCount === 0
    ? t('pages.app.ai.save.noTablesHint')
    : t('pages.app.ai.save.tablesHint', { count: props.tableCount }),
);

const canSubmit = computed(() => !props.busy && !!props.title.trim());
</script>

<template>
  <MudSheet
    :model-value="props.modelValue"
    :title="t('pages.app.ai.save.title')"
    @update:model-value="emit('update:modelValue', $event)"
  >
    <div class="ai-save">
      <label class="ai-save__field">
        <span class="ai-save__label">{{ t('pages.app.ai.save.label') }}</span>
        <input
          :value="props.title"
          class="ai-save__input"
          maxlength="120"
          :placeholder="t('pages.app.ai.save.placeholder')"
          @input="
            emit('update:title', ($event.target as HTMLInputElement).value)
          "
        />
      </label>
      <div class="ai-save__formats">
        <button
          class="ai-save__format"
          :class="{ 'is-active': props.format === 'docx' }"
          type="button"
          @click="emit('update:format', 'docx')"
        >
          Word（docx）
        </button>
        <button
          class="ai-save__format"
          :class="{ 'is-active': props.format === 'xlsx' }"
          :disabled="props.tableCount === 0"
          type="button"
          @click="emit('update:format', 'xlsx')"
        >
          Excel（xlsx）
        </button>
      </div>
      <p class="ai-save__hint">{{ hint }}</p>
      <button
        class="ai-save__submit"
        :disabled="!canSubmit"
        type="button"
        @click="emit('submit')"
      >
        {{
          props.busy
            ? t('pages.app.ai.save.saving')
            : t('pages.app.ai.save.submit')
        }}
      </button>
    </div>
  </MudSheet>
</template>
