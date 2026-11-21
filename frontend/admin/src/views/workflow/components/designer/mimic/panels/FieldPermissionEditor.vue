<script setup lang="ts">
import type { FieldPermissionRow } from '../model/types';

import { Button, Input, Select } from 'antdv-next';

defineOptions({ name: 'FieldPermissionEditor' });

const props = withDefaults(
  defineProps<{
    disabled?: boolean;
    /** 字段权限行 */
    modelValue: FieldPermissionRow[];
  }>(),
  { disabled: false },
);

const emit = defineEmits<{
  'update:modelValue': [rows: FieldPermissionRow[]];
}>();

const modes = [
  { label: '可编辑', value: 'editable' },
  { label: '只读', value: 'readonly' },
  { label: '隐藏', value: 'hidden' },
];

function addRow() {
  emit('update:modelValue', [...props.modelValue, { field: '', mode: 'readonly' }]);
}

function removeRow(index: number) {
  emit(
    'update:modelValue',
    props.modelValue.filter((_row, i) => i !== index),
  );
}

function updateRow(index: number, patch: Partial<FieldPermissionRow>) {
  emit(
    'update:modelValue',
    props.modelValue.map((row, i) => (i === index ? { ...row, ...patch } : row)),
  );
}
</script>

<template>
  <div class="flex flex-col gap-2">
    <div class="flex items-center justify-between">
      <span class="text-muted-foreground text-xs">
        字段级表单权限（键名需与表单数据字段一致）
      </span>
      <Button v-if="!disabled" size="small" type="link" @click="addRow">
        添加字段
      </Button>
    </div>
    <span v-if="modelValue.length === 0" class="text-muted-foreground text-xs">
      未配置时全部字段可编辑
    </span>
    <div
      v-for="(row, index) in modelValue"
      :key="index"
      class="flex items-center gap-2"
    >
      <Input
        :value="row.field"
        size="small"
        placeholder="字段键，如 amount"
        :disabled="disabled"
        @update:value="
          (value?: string | number) => updateRow(index, { field: String(value ?? '') })
        "
      />
      <Select
        :value="row.mode"
        size="small"
        class="w-24"
        :disabled="disabled"
        :options="modes"
        @update:value="(value: any) => updateRow(index, { mode: value })"
      />
      <Button
        v-if="!disabled"
        size="small"
        type="text"
        danger
        @click="removeRow(index)"
      >
        删除
      </Button>
    </div>
  </div>
</template>
