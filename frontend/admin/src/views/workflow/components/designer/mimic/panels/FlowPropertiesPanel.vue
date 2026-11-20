<script setup lang="ts">
import type { TreeVo } from '@/api/workflow/designer/model';

import { computed } from 'vue';

import { Input, Tag, TreeSelect } from 'antdv-next';

import { useFlowEditor } from '../composables/use-flow-editor';
import { firstFieldError } from '../model/issues';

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
const issues = editor.issues;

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

const nameError = computed(() =>
  firstFieldError(issues.value, undefined, 'flowName'),
);
const codeError = computed(() =>
  firstFieldError(issues.value, undefined, 'flowCode'),
);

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
        :status="nameError ? 'error' : undefined"
        placeholder="请输入流程名称"
      />
      <span v-if="nameError" class="text-xs text-red-500">{{ nameError }}</span>
    </div>
    <div class="flex flex-col gap-1">
      <span class="text-muted-foreground text-xs">流程编码</span>
      <Input
        v-model:value="flowCode"
        :disabled="editor.disabled"
        :status="codeError ? 'error' : undefined"
        placeholder="请输入流程编码"
      />
      <span v-if="codeError" class="text-xs text-red-500">{{ codeError }}</span>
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

    <div class="text-muted-foreground flex flex-col gap-1 text-xs">
      <span>定义 ID：{{ document.id || '保存后生成' }}</span>
      <span>当前版本：{{ document.version || '-' }}</span>
      <span>修改即时写回，Ctrl/Cmd+S 保存；发布请使用顶栏“发布”。</span>
    </div>
  </div>
</template>
