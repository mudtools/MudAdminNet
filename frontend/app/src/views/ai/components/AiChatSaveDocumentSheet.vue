<script setup lang="ts">
import { computed } from 'vue';

import MudSheet from '@/components/MudSheet.vue';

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
    ? '本条回答中没有表格，暂不支持导出 Excel。'
    : `检测到 ${props.tableCount} 个表格，导出 Excel 时每个表格一个工作表。`,
);

const canSubmit = computed(() => !props.busy && !!props.title.trim());
</script>

<template>
  <MudSheet
    :model-value="props.modelValue"
    title="保存为文档"
    @update:model-value="emit('update:modelValue', $event)"
  >
    <div class="ai-save">
      <label class="ai-save__field">
        <span class="ai-save__label">标题</span>
        <input
          :value="props.title"
          class="ai-save__input"
          maxlength="120"
          placeholder="请输入文档标题"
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
        {{ props.busy ? '保存中…' : '保存为草稿' }}
      </button>
    </div>
  </MudSheet>
</template>
