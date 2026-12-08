<script setup lang="ts">
import { CloseCircleFilled, SearchOutlined } from '@antdv-next/icons';
import { Input } from 'antdv-next';

withDefaults(
  defineProps<{
    clearable?: boolean;
    disabled?: boolean;
    placeholder?: string;
    value?: string;
  }>(),
  {
    clearable: true,
    disabled: false,
    placeholder: '',
    value: '',
  },
);

const emit = defineEmits<{
  clear: [];
  open: [];
}>();

function handleOpen() {
  emit('open');
}
</script>

<template>
  <Input
    :disabled="disabled"
    :placeholder="placeholder"
    :value="value"
    class="cursor-pointer"
    readonly
    @click="handleOpen"
    @keydown.enter="handleOpen"
  >
    <template #suffix>
      <span class="flex items-center gap-1">
        <CloseCircleFilled
          v-if="value && clearable && !disabled"
          :title="$t('pages.common.clear')"
          class="text-muted-foreground hover:text-foreground cursor-pointer"
          @click.stop="emit('clear')"
        />
        <SearchOutlined class="text-muted-foreground" />
      </span>
    </template>
  </Input>
</template>
