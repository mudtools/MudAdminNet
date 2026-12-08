<script setup lang="ts">
import { CloseCircleFilled, SearchOutlined } from '@antdv-next/icons';
import { Input } from 'antdv-next';

withDefaults(
  defineProps<{
    clearable?: boolean;
    /** 已选数量；多选时用于在输入框尾部提示总数 */
    count?: number;
    disabled?: boolean;
    placeholder?: string;
    value?: string;
  }>(),
  {
    clearable: true,
    count: 0,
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
        <span v-if="count > 1" class="text-muted-foreground text-xs">
          {{ count }}
        </span>
        <CloseCircleFilled
          v-if="value && clearable && !disabled"
          class="text-muted-foreground hover:text-foreground cursor-pointer"
          @click.stop="emit('clear')"
        />
        <SearchOutlined class="text-muted-foreground" />
      </span>
    </template>
  </Input>
</template>
