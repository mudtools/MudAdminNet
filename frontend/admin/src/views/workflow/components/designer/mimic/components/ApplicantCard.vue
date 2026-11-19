<script setup lang="ts">
import { computed } from 'vue';

import { UserOutlined } from '@antdv-next/icons';

import { useFlowEditor } from '../composables/use-flow-editor';
import { permissionSummary } from '../model/summary';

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
  <div
    class="bg-card group relative flex min-h-[64px] cursor-pointer items-center gap-3 rounded-lg border px-3 py-2 transition-all duration-150"
    :class="[
      selected
        ? 'border-primary ring-primary/20 ring-2'
        : 'border-border hover:shadow-sm',
    ]"
    role="button"
    tabindex="0"
    @click="handleSelect"
    @keydown.enter="handleSelect"
  >
    <span
      class="flex size-8 shrink-0 items-center justify-center rounded-full bg-emerald-500/10 text-emerald-600"
    >
      <UserOutlined />
    </span>
    <div class="min-w-0 flex-1">
      <div class="truncate text-sm font-medium">
        {{ applicant.name || '发起人' }}
      </div>
      <div class="text-muted-foreground truncate text-xs">
        {{ summary }}
      </div>
    </div>
    <span class="text-muted-foreground shrink-0 text-xs">发起人</span>
  </div>
</template>
