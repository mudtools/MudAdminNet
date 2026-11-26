<script setup lang="ts">
import type { ListenerVo } from '@/api/workflow/designer/model';
import type { ListenerRow } from '@mud/workflow/core';

import { computed } from 'vue';

import { DeleteOutlined } from '@antdv-next/icons';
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

const typeOptions = [
  { label: '开始', value: 'start' },
  { label: '分派', value: 'assignment' },
  { label: '完成', value: 'finish' },
  { label: '创建', value: 'create' },
];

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
                  message: '监听器类型不能为空',
                  trigger: 'change',
                },
              ]
            : undefined
        "
      >
        <Select
          v-model:value="row.listenerType"
          :options="typeOptions"
          placeholder="请选择"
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
                  message: '监听器路径不能为空',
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
          placeholder="请输入或选择"
          :disabled="disabled"
          @select="(path: string) => handlePathSelect(path, row)"
          @change="(path: string) => handlePathChange(path, row)"
        />
        <AutoComplete
          v-else
          v-model:value="row.listenerPath"
          placeholder="路径（可输入类路径）"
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
      增加行
    </Button>
    <div
      v-if="!disabled && pathMode === 'select' && listeners.length === 0"
      class="text-muted-foreground text-xs"
    >
      当前没有注册的监听器 SPI：可直接输入类路径或 #{...} 表达式；宿主可通过
      IWorkflowListener 注册下拉项。
    </div>
  </div>
</template>
