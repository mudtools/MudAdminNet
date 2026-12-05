<script setup lang="ts">
import { computed } from 'vue';

import { firstFieldError, permissionSummary } from '@mud/workflow/core';
import { Input, Tag } from 'antdv-next';

import { useFlowEditor } from '../composables/use-flow-editor';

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
      <h3 class="text-sm font-semibold">
        {{ $t('pages.workflow.mimic.applicantPanel.title') }}
      </h3>
      <Tag color="blue">{{
        $t('pages.workflow.mimic.applicantPanel.startPoint')
      }}</Tag>
    </div>
    <div class="flex flex-col gap-1">
      <span class="text-muted-foreground text-xs">{{
        $t('pages.workflow.mimic.applicantPanel.name')
      }}</span>
      <Input
        v-model:value="name"
        :disabled="editor.disabled"
        :status="nameError ? 'error' : undefined"
        :placeholder="$t('pages.workflow.mimic.applicantPanel.namePlaceholder')"
      />
      <span v-if="nameError" class="text-xs text-red-500">{{ nameError }}</span>
    </div>
    <div class="flex flex-col gap-1">
      <span class="text-muted-foreground text-xs">{{
        $t('pages.workflow.mimic.applicantPanel.whoCanStart')
      }}</span>
      <span class="text-xs">{{ summary }}</span>
      <span class="text-muted-foreground text-xs">
        {{ $t('pages.workflow.mimic.applicantPanel.permissionHint') }}
      </span>
    </div>
  </div>
</template>
