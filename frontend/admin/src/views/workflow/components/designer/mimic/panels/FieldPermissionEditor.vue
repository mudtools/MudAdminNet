<script setup lang="ts">
import type { FieldPermissionRow } from '@mud/workflow/core';

import { Button, Select } from 'antdv-next';

defineOptions({ name: 'FieldPermissionEditor' });

const props = withDefaults(
  defineProps<{
    disabled?: boolean;
    /** 在线表单字段选项（来自 /workflow/form/{id}/fields） */
    fields?: { label: string; value: string }[];
    /** 字段权限行 */
    modelValue: FieldPermissionRow[];
    /** 服务端托管字段路径（单据编号）：只允许配置隐藏，值始终由服务端生成 */
    serverOwnedFields?: string[];
  }>(),
  { disabled: false, fields: () => [], serverOwnedFields: () => [] },
);

const emit = defineEmits<{
  'update:modelValue': [rows: FieldPermissionRow[]];
}>();

const defaultModes = [
  { label: '可编辑', value: 'editable' },
  { label: '只读', value: 'readonly' },
  { label: '必填', value: 'required' },
  { label: '隐藏', value: 'hidden' },
];

/** 单据编号等托管字段只开放“隐藏”（其余模式对服务端生成值无意义） */
function modesOf(field: string) {
  return props.serverOwnedFields.includes(field)
    ? [{ label: '隐藏', value: 'hidden' }]
    : defaultModes;
}

function addRow() {
  emit('update:modelValue', [
    ...props.modelValue,
    { field: '', mode: 'readonly' },
  ]);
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
    props.modelValue.map((row, i) =>
      i === index ? { ...row, ...patch } : row,
    ),
  );
}

function changeField(index: number, value: any) {
  const field = String(value ?? '');
  const mode = props.serverOwnedFields.includes(field)
    ? 'hidden'
    : (props.modelValue[index]?.mode ?? 'readonly');
  updateRow(index, { field, mode });
}
</script>

<template>
  <div class="flex flex-col gap-2">
    <div class="flex items-center justify-between">
      <span class="text-muted-foreground text-xs">
        字段级表单权限（保存时校验字段路径必须存在于绑定表单，悬空键会被拒绝）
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
      <Select
        :value="row.field || undefined"
        size="small"
        show-search
        allow-clear
        class="flex-1"
        placeholder="字段键，如 amount"
        :disabled="disabled"
        :options="fields"
        @update:value="(value: any) => changeField(index, value)"
      />
      <Select
        :value="row.mode"
        size="small"
        class="w-24"
        :disabled="disabled"
        :options="modesOf(row.field)"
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
