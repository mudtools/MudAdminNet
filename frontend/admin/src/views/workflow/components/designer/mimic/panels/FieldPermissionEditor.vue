<script setup lang="ts">
import type {
  FieldPermissionRow,
  WorkflowFieldDescriptor,
} from '@mud/workflow/core';

import { computed } from 'vue';

import { useI18n } from '@mud/ui/locales';
import { Button, Select } from 'antdv-next';

defineOptions({ name: 'FieldPermissionEditor' });

const props = withDefaults(
  defineProps<{
    disabled?: boolean;
    /** 当前绑定表单的统一字段描述符目录。 */
    fieldDescriptors?: readonly WorkflowFieldDescriptor[];
    /** 字段权限行 */
    modelValue: FieldPermissionRow[];
  }>(),
  { disabled: false, fieldDescriptors: () => [] },
);

const emit = defineEmits<{
  'update:modelValue': [rows: FieldPermissionRow[]];
}>();

const { t } = useI18n() as unknown as {
  t: (key: string, args?: Record<string, unknown>) => string;
};

const defaultModes = [
  {
    labelKey: 'pages.workflow.mimic.fieldPermission.modeEditable',
    value: 'editable',
  },
  {
    labelKey: 'pages.workflow.mimic.fieldPermission.modeReadonly',
    value: 'readonly',
  },
  {
    labelKey: 'pages.workflow.mimic.fieldPermission.modeRequired',
    value: 'required',
  },
  {
    labelKey: 'pages.workflow.mimic.fieldPermission.modeHidden',
    value: 'hidden',
  },
];

const modeOptions = computed(() =>
  defaultModes.map((mode) => ({
    label: t(mode.labelKey),
    value: mode.value,
  })),
);

const fieldOptions = computed(() =>
  props.fieldDescriptors
    .filter((field) => field.permissionable)
    .map((field) => ({
      label: `${field.title} (${field.path})`,
      value: field.path,
    })),
);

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

function changeField(index: number, value: unknown) {
  const field = String(value ?? '');
  updateRow(index, {
    field,
    mode: props.modelValue[index]?.mode ?? 'readonly',
  });
}
</script>

<template>
  <div class="flex flex-col gap-2">
    <div class="flex items-center justify-between">
      <span class="text-muted-foreground text-xs">
        {{ $t('pages.workflow.mimic.fieldPermission.hint') }}
      </span>
      <Button v-if="!disabled" size="small" type="link" @click="addRow">
        {{ $t('pages.workflow.mimic.fieldPermission.addField') }}
      </Button>
    </div>
    <span v-if="modelValue.length === 0" class="text-muted-foreground text-xs">
      {{ $t('pages.workflow.mimic.fieldPermission.emptyHint') }}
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
        :placeholder="
          $t('pages.workflow.mimic.fieldPermission.fieldPlaceholder')
        "
        :disabled="disabled"
        :options="fieldOptions"
        @update:value="(value: any) => changeField(index, value)"
      />
      <Select
        :value="row.mode"
        size="small"
        class="w-24"
        :disabled="disabled"
        :options="modeOptions"
        @update:value="(value: any) => updateRow(index, { mode: value })"
      />
      <Button
        v-if="!disabled"
        size="small"
        type="text"
        danger
        @click="removeRow(index)"
      >
        {{ $t('pages.common.delete') }}
      </Button>
    </div>
  </div>
</template>
