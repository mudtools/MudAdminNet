<script setup lang="ts">
import type { ChildNodeVo } from '@/api/workflow/designer/model';

import { computed } from 'vue';

import { isKnownPermissionCode, permissionCodeLabel } from '@mud/workflow/core';
import { CheckboxGroup, Input, RadioGroup, Select } from 'antdv-next';

defineOptions({ name: 'FormPermissionPanel' });

const props = withDefaults(
  defineProps<{
    disabled?: boolean;
    items?: ChildNodeVo[];
    modelValue?: Record<string, any>;
  }>(),
  {
    items: () => [],
    modelValue: () => ({}),
    disabled: false,
  },
);

const emit = defineEmits<{
  'update:modelValue': [value: Record<string, any>];
}>();

const knownItems = computed(() =>
  props.items.filter((item) => isKnownPermissionCode(item.code)),
);

function dictOptions(item: ChildNodeVo) {
  return (item.dict ?? []).map((dict) => ({
    label: dict.label,
    value: String(dict.value),
  }));
}

function setValue(code: string | undefined, value: any) {
  if (!code) return;
  emit('update:modelValue', { ...props.modelValue, [code]: value });
}

function valuesOf(item: ChildNodeVo): string[] {
  const value = item.code ? props.modelValue[item.code] : undefined;
  if (Array.isArray(value)) return value.map(String);
  if (value === undefined || value === null || value === '') return [];
  return String(value).split(',').filter(Boolean);
}

function singleOf(item: ChildNodeVo): string | undefined {
  const value = item.code ? props.modelValue[item.code] : undefined;
  if (value === undefined || value === null || value === '') return undefined;
  return String(value);
}

function handleCheckbox(item: ChildNodeVo, value: (number | string)[]) {
  setValue(
    item.code,
    value.map((entry) => String(entry)),
  );
}
</script>

<template>
  <div class="flex flex-col gap-3">
    <div
      v-for="item in knownItems"
      :key="item.code"
      class="flex flex-col gap-1"
    >
      <div class="flex items-center justify-between gap-2">
        <span class="text-xs font-medium">
          {{ permissionCodeLabel(item.code) }}
        </span>
        <span class="text-muted-foreground text-[11px]">{{ item.code }}</span>
      </div>
      <CheckboxGroup
        v-if="item.multiple && (item.type === 3 || item.type === 4)"
        :value="valuesOf(item)"
        :options="dictOptions(item)"
        :disabled="disabled"
        @update:value="
          (value: (number | string)[]) => handleCheckbox(item, value)
        "
      />
      <RadioGroup
        v-else-if="item.type === 4"
        :value="singleOf(item)"
        :options="dictOptions(item)"
        :disabled="disabled"
        @update:value="(value: any) => setValue(item.code, String(value))"
      />
      <Select
        v-else-if="item.type === 3"
        :value="singleOf(item)"
        :options="dictOptions(item)"
        :disabled="disabled"
        allow-clear
        :placeholder="
          item.desc ||
          $t('pages.workflow.mimic.formPermission.selectPlaceholder', {
            label: permissionCodeLabel(item.code),
          })
        "
        @update:value="(value: any) => setValue(item.code, value)"
      />
      <Input
        v-else
        :value="singleOf(item)"
        :disabled="disabled"
        :placeholder="item.desc"
        @update:value="(value: string) => setValue(item.code, value)"
      />
    </div>
    <div v-if="knownItems.length === 0" class="text-muted-foreground text-xs">
      {{ $t('pages.workflow.mimic.formPermission.empty') }}
    </div>
    <div class="text-muted-foreground text-xs">
      {{ $t('pages.workflow.mimic.formPermission.fieldHint') }}
    </div>
  </div>
</template>
