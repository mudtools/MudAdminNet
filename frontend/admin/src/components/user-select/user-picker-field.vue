<script setup lang="ts">
import type { User } from '@/api/system/user/model';

import { ref, watch } from 'vue';

import PickerTrigger from '@/components/entity-picker/picker-trigger.vue';
import UserSelectModal from '@/components/user-select/user-select-modal.vue';
import { useVbenModal } from '@mud/ui/popup';

const props = withDefaults(
  defineProps<{
    defaultStatus?: string;
    disabled?: boolean;
    modalTitle?: string;
    placeholder?: string;
    value?: string;
  }>(),
  {
    defaultStatus: '0',
    disabled: false,
    modalTitle: '',
    placeholder: '',
    value: '',
  },
);

const emit = defineEmits<{
  'update:value': [value: string | undefined];
}>();

const selected = ref<User>();
const [UserSelectModalComponent, modalApi] = useVbenModal({
  connectedComponent: UserSelectModal,
});

watch(
  () => props.value,
  (value) => {
    if (!value || String(selected.value?.userId ?? '') !== String(value)) {
      selected.value = undefined;
    }
  },
  { immediate: true },
);

function openPicker() {
  if (props.disabled) {
    return;
  }
  modalApi.setData({ userList: selected.value ? [selected.value] : [] });
  modalApi.open();
}

function handleFinish(users: User[]) {
  const current = users[0];
  if (!current) {
    return;
  }
  selected.value = current;
  emit('update:value', String(current.userId));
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
        placeholder || $t('pages.components.userSelect.placeholder')
      "
      :value="selected?.nickName || value"
      @clear="handleClear"
      @open="openPicker"
    />
    <UserSelectModalComponent
      :default-status="defaultStatus"
      :modal-title="
        modalTitle || $t('pages.components.userSelect.defaultTitle')
      "
      mode="single"
      @finish="handleFinish"
    />
  </div>
</template>
