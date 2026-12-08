<script setup lang="ts">
import type { DocumentItem } from '@/api/document/model';

import { ref, watch } from 'vue';

import DocumentSelectModal from '@/components/document-select/document-select-modal.vue';
import PickerTrigger from '@/components/entity-picker/picker-trigger.vue';

type StatusFilter = 'All' | DocumentItem['status'];

const props = withDefaults(
  defineProps<{
    defaultStatus?: StatusFilter;
    disabled?: boolean;
    modalTitle?: string;
    placeholder?: string;
    value?: string;
  }>(),
  {
    defaultStatus: 'All',
    disabled: false,
    modalTitle: '',
    placeholder: '',
    value: '',
  },
);

const emit = defineEmits<{
  'update:value': [value: string | undefined];
}>();

const open = ref(false);
const selected = ref<DocumentItem>();

watch(
  () => props.value,
  (value) => {
    if (!value || String(selected.value?.id ?? '') !== String(value)) {
      selected.value = undefined;
    }
  },
  { immediate: true },
);

function openPicker() {
  if (!props.disabled) {
    open.value = true;
  }
}

function handleFinish(rows: DocumentItem[]) {
  const current = rows[0];
  if (!current) {
    return;
  }
  selected.value = current;
  emit('update:value', String(current.id));
}

function handleClear() {
  selected.value = undefined;
  emit('update:value', undefined);
}
</script>

<template>
  <div>
    <PickerTrigger
      :disabled="disabled"
      :placeholder="
        placeholder || $t('pages.components.documentSelect.placeholder')
      "
      :value="selected?.name || value"
      @clear="handleClear"
      @open="openPicker"
    />
    <DocumentSelectModal
      v-model:open="open"
      :default-status="defaultStatus"
      mode="single"
      :title="modalTitle || $t('pages.components.documentSelect.defaultTitle')"
      @finish="handleFinish"
    />
  </div>
</template>
