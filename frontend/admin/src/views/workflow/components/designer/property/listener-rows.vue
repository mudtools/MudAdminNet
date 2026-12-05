<script setup lang="ts">
import type { ListenerVo } from '@/api/workflow/designer/model';
import type { ListenerRow } from '@mud/workflow/core';

import { computed } from 'vue';

import { DeleteOutlined } from '@antdv-next/icons';
import { useI18n } from '@mud/ui/locales';
import { AutoComplete, Button, FormItem, Select } from 'antdv-next';

defineOptions({ name: 'ListenerRows' });

const props = withDefaults(
  defineProps<{
    disabled?: boolean;
    /** 监听器下拉数据（listener-list 下发；pathMode=select 时使用） */
    listeners?: ListenerVo[];
    /** 路径编辑方式：input 纯输入（开始节点）/ select 可输入可选择（中间节点/基础信息） */
    pathMode?: 'input' | 'select';
    /** 是否启用必填校验（中间节点/基础信息启用） */
    required?: boolean;
    /** 监听器行（与父级 form.listenerRows 共享引用） */
    rows: ListenerRow[];
  }>(),
  {
    disabled: false,
    listeners: () => [],
    pathMode: 'select',
    required: false,
  },
);

const { t } = useI18n() as unknown as {
  t: (key: string, args?: Record<string, unknown>) => string;
};

const typeOptionDefs = [
  { labelKey: 'pages.workflow.designer.listener.type.start', value: 'start' },
  {
    labelKey: 'pages.workflow.designer.listener.type.assignment',
    value: 'assignment',
  },
  { labelKey: 'pages.workflow.designer.listener.type.finish', value: 'finish' },
  { labelKey: 'pages.workflow.designer.listener.type.create', value: 'create' },
];

const typeOptions = computed(() =>
  typeOptionDefs.map((item) => ({
    label: t(item.labelKey),
    value: item.value,
  })),
);

/** 共享引用别名：增删行直接作用于父级 form.listenerRows */
const rows = computed(() => props.rows);

function pathOptions() {
  return props.listeners.map((item) => ({
    value: item.path ?? '',
    label: item.description ?? item.path ?? '',
  }));
}

function handleAddRow() {
  rows.value.push({ listenerType: '', listenerPath: '' });
}

function handleDeleteRow(index: number) {
  rows.value.splice(index, 1);
}

/** 选中监听器下拉项时级联回填类型；清空路径同时清空类型 */
function handlePathSelect(path: string, row: ListenerRow) {
  const matched = props.listeners.find((item) => item.path === path);
  row.listenerType = matched?.type ?? '';
}

function handlePathChange(path: string, row: ListenerRow) {
  if (!path) row.listenerType = '';
}

function filterOption(
  input: string,
  option: { label?: string; value?: string },
) {
  const keyword = input.toLowerCase();
  return (
    (option.value ?? '').toLowerCase().includes(keyword) ||
    (option.label ?? '').toLowerCase().includes(keyword)
  );
}
</script>

<template>
  <div class="flex flex-col gap-2">
    <div
      v-for="(row, index) in rows"
      :key="index"
      class="flex items-start gap-2"
    >
      <FormItem
        class="mb-0 w-[120px] shrink-0"
        :name="required ? ['listenerRows', index, 'listenerType'] : undefined"
        :rules="
          required
            ? [
                {
                  required: true,
                  message: $t('pages.workflow.designer.listener.typeRequired'),
                  trigger: 'change',
                },
              ]
            : undefined
        "
      >
        <Select
          v-model:value="row.listenerType"
          :options="typeOptions"
          :placeholder="
            $t('pages.workflow.designer.listener.selectPlaceholder')
          "
          :disabled="disabled"
        />
      </FormItem>
      <FormItem
        class="mb-0 min-w-0 flex-1"
        :name="required ? ['listenerRows', index, 'listenerPath'] : undefined"
        :rules="
          required
            ? [
                {
                  required: true,
                  message: $t('pages.workflow.designer.listener.pathRequired'),
                  trigger: 'blur',
                },
              ]
            : undefined
        "
      >
        <AutoComplete
          v-if="pathMode === 'select'"
          v-model:value="row.listenerPath"
          :options="pathOptions()"
          :filter-option="filterOption"
          :placeholder="$t('pages.workflow.designer.listener.inputOrSelect')"
          :disabled="disabled"
          @select="(path: string) => handlePathSelect(path, row)"
          @change="(path: string) => handlePathChange(path, row)"
        />
        <AutoComplete
          v-else
          v-model:value="row.listenerPath"
          :placeholder="$t('pages.workflow.designer.listener.pathPlaceholder')"
          :disabled="disabled"
        />
      </FormItem>
      <Button
        v-if="!disabled"
        type="text"
        danger
        class="shrink-0"
        @click="handleDeleteRow(index)"
      >
        <template #icon><DeleteOutlined /></template>
      </Button>
    </div>
    <Button v-if="!disabled" dashed block @click="handleAddRow">
      {{ $t('pages.workflow.designer.listener.addRow') }}
    </Button>
    <div
      v-if="!disabled && pathMode === 'select' && listeners.length === 0"
      class="text-muted-foreground text-xs"
    >
      {{ $t('pages.workflow.designer.listener.noSpiHint') }}
    </div>
  </div>
</template>
