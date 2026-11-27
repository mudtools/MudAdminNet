<script setup lang="ts">
import { computed } from 'vue';

import { permissionSummary } from '@mud/workflow/core';

import { useFlowEditor } from '../composables/use-flow-editor';
import NodeCardShell from './NodeCardShell.vue';

defineOptions({ name: 'ApplicantCard' });

const editor = useFlowEditor();

const applicant = computed(() => editor.document.value.applicant);
const selected = computed(() => editor.selection.value.type === 'applicant');
const summary = computed(() =>
  permissionSummary(applicant.value.permissionFlag, editor.nameMap.value),
);

function handleSelect() {
  editor.select({ type: 'applicant' });
}
</script>

<template>
  <NodeCardShell
    tone="applicant"
    title="发起人"
    :selected="selected"
    :disabled="editor.disabled"
    @select="handleSelect"
  >
    <div class="flex items-center gap-2">
      <span class="min-w-0 flex-1">
        <span class="block truncate text-sm font-medium">
          {{ applicant.name || '发起人' }}
        </span>
        <span class="text-muted-foreground block truncate text-xs">
          {{ summary }}
        </span>
      </span>
      <span class="text-muted-foreground shrink-0 text-xs">谁可以发起</span>
    </div>
  </NodeCardShell>
</template>
