<script setup lang="ts">
import type { ListenerVo, TreeVo } from '@/api/workflow/designer/model';

import type { ListenerRow } from '../../property/property-format';

import { computed, onMounted, ref, watch } from 'vue';

import { listenerList } from '@/api/workflow/designer';
import { Input, Tag, TreeSelect } from 'antdv-next';

import ListenerRows from '../../property/listener-rows.vue';
import {
  joinListenerPath,
  joinListenerType,
  parseListenerRows,
} from '../../property/property-format';
import { useFlowEditor } from '../composables/use-flow-editor';

defineOptions({ name: 'FlowPropertiesPanel' });

withDefaults(
  defineProps<{
    categoryList?: TreeVo[];
    formPathList?: TreeVo[];
  }>(),
  {
    categoryList: () => [],
    formPathList: () => [],
  },
);

const editor = useFlowEditor();
const document = editor.document;
const listeners = ref<ListenerVo[]>([]);

const rows = ref<ListenerRow[]>(
  parseListenerRows(document.value.listenerType, document.value.listenerPath),
);
if (rows.value.length === 0) rows.value = [{}];

const flowName = computed({
  get: () => document.value.flowName,
  set: (value: string) =>
    editor.commit(
      (draft) => {
        draft.flowName = value;
      },
      { historyKey: 'flow.flowName' },
    ),
});

const flowCode = computed({
  get: () => document.value.flowCode,
  set: (value: string) =>
    editor.commit(
      (draft) => {
        draft.flowCode = value;
      },
      { historyKey: 'flow.flowCode' },
    ),
});

const category = computed({
  get: () => document.value.category,
  set: (value: string) =>
    editor.commit((draft) => {
      draft.category = value;
    }),
});

const formPath = computed({
  get: () => document.value.formPath ?? '',
  set: (value: string) =>
    editor.commit(
      (draft) => {
        draft.formPath = value;
      },
      { historyKey: 'flow.formPath' },
    ),
});

const statusText = computed(() => {
  const status = document.value.isPublish;
  if (status === 1) return '已发布';
  if (status === 9) return '已失效';
  return '未发布';
});

watch(
  rows,
  (value) => {
    editor.commit(
      (draft) => {
        draft.listenerType = joinListenerType(value) || undefined;
        draft.listenerPath = joinListenerPath(value) || undefined;
      },
      { historyKey: 'flow.listener' },
    );
  },
  { deep: true },
);

onMounted(async () => {
  try {
    listeners.value = await listenerList();
  } catch {
    listeners.value = [];
  }
});

const categoryFieldNames = {
  children: 'children',
  label: 'name',
  value: 'id',
};
</script>

<template>
  <div class="flex flex-col gap-4">
    <div class="flex items-center justify-between">
      <h3 class="text-sm font-semibold">流程属性</h3>
      <Tag :color="document.isPublish === 1 ? 'green' : 'default'">
        {{ statusText }}
      </Tag>
    </div>

    <div class="flex flex-col gap-1">
      <span class="text-muted-foreground text-xs">流程名称</span>
      <Input
        v-model:value="flowName"
        :disabled="editor.disabled"
        placeholder="请输入流程名称"
      />
    </div>
    <div class="flex flex-col gap-1">
      <span class="text-muted-foreground text-xs">流程编码</span>
      <Input
        v-model:value="flowCode"
        :disabled="editor.disabled"
        placeholder="请输入流程编码"
      />
    </div>
    <div class="flex flex-col gap-1">
      <span class="text-muted-foreground text-xs">流程分类</span>
      <TreeSelect
        v-model:value="category"
        :tree-data="categoryList"
        :field-names="categoryFieldNames"
        :disabled="editor.disabled"
        allow-clear
        placeholder="请选择流程分类"
        tree-default-expand-all
      />
    </div>
    <div class="flex flex-col gap-1">
      <span class="text-muted-foreground text-xs">审批表单路径</span>
      <TreeSelect
        v-if="formPathList.length > 0"
        v-model:value="formPath"
        :tree-data="formPathList"
        :field-names="categoryFieldNames"
        :disabled="editor.disabled"
        allow-clear
        placeholder="请选择表单路径"
        tree-default-expand-all
      />
      <Input
        v-else
        v-model:value="formPath"
        :disabled="editor.disabled"
        placeholder="如 system/process/approve"
      />
    </div>

    <div class="flex flex-col gap-2">
      <span class="text-muted-foreground text-xs">流程监听器</span>
      <ListenerRows
        :rows="rows"
        :disabled="editor.disabled"
        :listeners="listeners"
      />
    </div>

    <div class="text-muted-foreground text-xs">
      版本：{{ document.version || '-' }} · 发布状态在流程定义列表操作
    </div>
  </div>
</template>
