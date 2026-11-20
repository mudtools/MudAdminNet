<script setup lang="ts">
import { computed } from 'vue';

import { Input, Tag } from 'antdv-next';

import { useFlowEditor } from '../composables/use-flow-editor';
import { firstFieldError } from '../model/issues';
import { permissionSummary } from '../model/summary';

defineOptions({ name: 'ApplicantPanel' });

const editor = useFlowEditor();
const document = editor.document;

const name = computed({
  get: () => document.value.applicant.name,
  set: (value: string) =>
    editor.commit(
      (draft) => {
        draft.applicant.name = value;
      },
      { historyKey: 'applicant.name' },
    ),
});

const summary = computed(() =>
  permissionSummary(
    document.value.applicant.permissionFlag,
    editor.nameMap.value,
  ),
);
const nameError = computed(() =>
  firstFieldError(editor.issues.value, undefined, 'applicantName'),
);
</script>

<template>
  <div class="flex flex-col gap-4">
    <div class="flex items-center justify-between">
      <h3 class="text-sm font-semibold">发起人</h3>
      <Tag color="blue">流程起点</Tag>
    </div>
    <div class="flex flex-col gap-1">
      <span class="text-muted-foreground text-xs">发起人名称</span>
      <Input
        v-model:value="name"
        :disabled="editor.disabled"
        :status="nameError ? 'error' : undefined"
        placeholder="如 发起人"
      />
      <span v-if="nameError" class="text-xs text-red-500">{{ nameError }}</span>
    </div>
    <div class="flex flex-col gap-1">
      <span class="text-muted-foreground text-xs">谁可以发起</span>
      <span class="text-xs">{{ summary }}</span>
      <span class="text-muted-foreground text-xs">
        发起权限由流程定义统一配置，本期设计器不提供修改入口。
      </span>
    </div>
  </div>
</template>
