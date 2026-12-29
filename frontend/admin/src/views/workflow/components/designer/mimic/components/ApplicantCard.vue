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
  editor.openPanelOnSelect?.();
}
</script>

<template>
  <NodeCardShell
    tone="applicant"
    :title="$t('pages.workflow.mimic.applicantCard.title')"
    :selected="selected"
    :disabled="editor.disabled"
    @select="handleSelect"
  >
    <div class="flex items-center gap-2">
      <span class="min-w-0 flex-1">
        <span class="block truncate text-sm font-medium">
          {{
            applicant.name ||
            $t('pages.workflow.mimic.flowOutline.unnamedApplicant')
          }}
        </span>
        <span class="text-muted-foreground block truncate text-xs">
          {{ summary }}
        </span>
      </span>
      <span class="text-muted-foreground shrink-0 text-xs">{{
        $t('pages.workflow.mimic.applicantCard.whoCanStart')
      }}</span>
    </div>
  </NodeCardShell>
</template>
