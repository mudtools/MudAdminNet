<script setup lang="ts">
import type {
  FlowDocument,
  FlowIssue,
  FlowStep,
  Selection,
} from '@mud/workflow/core';

import { computed } from 'vue';

import { branchTypeLabel } from '@mud/workflow/core';

defineOptions({ name: 'FlowOutline' });

const props = defineProps<{
  document: FlowDocument;
  issues: FlowIssue[];
  selection: Selection;
}>();

const emit = defineEmits<{ select: [selection: Selection] }>();

type OutlineKind = 'applicant' | 'approval' | 'branch' | 'condition' | 'end';

interface OutlineRow {
  key: string;
  label: string;
  depth: number;
  kind: OutlineKind;
  selection?: Selection;
  error: boolean;
}

function keyOf(selection: Selection): string {
  switch (selection.type) {
    case 'applicant': {
      return 'applicant';
    }
    case 'branch': {
      return `branch:${selection.id}`;
    }
    case 'condition': {
      return `condition:${selection.branchId}`;
    }
    case 'step': {
      return `step:${selection.id}`;
    }
    default: {
      return 'flow';
    }
  }
}

const activeKey = computed(() => keyOf(props.selection));

function hasError(predicate: (issue: FlowIssue) => boolean): boolean {
  return props.issues.some(
    (issue) => issue.level === 'error' && predicate(issue),
  );
}

const rows = computed<OutlineRow[]>(() => {
  const list: OutlineRow[] = [
    {
      key: 'applicant',
      label: `发起人 · ${props.document.applicant.name || '发起人'}`,
      depth: 0,
      kind: 'applicant',
      selection: { type: 'applicant' },
      error: hasError((issue) => issue.field === 'applicantName'),
    },
  ];
  walk(props.document.steps, 0, list);
  list.push({
    key: 'end',
    label: '流程结束',
    depth: 0,
    kind: 'end',
    error: false,
  });
  return list;
});

function walk(steps: FlowStep[], depth: number, list: OutlineRow[]) {
  for (const step of steps) {
    if (step.kind === 'approval') {
      list.push({
        key: `step:${step.id}`,
        label: step.name || '未命名审批节点',
        depth,
        kind: 'approval',
        selection: { type: 'step', id: step.id },
        error: hasError((issue) => issue.stepId === step.id),
      });
      continue;
    }
    list.push({
      key: `branch:${step.id}`,
      label: branchTypeLabel(step),
      depth,
      kind: 'branch',
      selection: { type: 'branch', id: step.id },
      error: hasError((issue) => issue.stepId === step.id && !issue.branchId),
    });
    step.branches.forEach((branch, index) => {
      const isDefault =
        branch.condition !== undefined && !branch.condition.trim();
      list.push({
        key: `condition:${branch.id}`,
        label: step.decision
          ? isDefault
            ? `else 规则（匹配顺序${index + 1}）`
            : `规则${index + 1}（匹配顺序${index + 1}）`
          : step.gateway === 'parallel'
            ? `分支${index + 1}`
            : isDefault
              ? `默认条件（优先级${index + 1}）`
              : `条件${index + 1}（优先级${index + 1}）`,
        depth: depth + 1,
        kind: 'condition',
        selection: {
          type: 'condition',
          branchId: branch.id,
          branchIndex: index,
        },
        error: hasError((issue) => issue.branchId === branch.id),
      });
      walk(branch.steps, depth + 2, list);
    });
  }
}

function handleSelect(row: OutlineRow) {
  if (row.selection) emit('select', row.selection);
}
</script>

<template>
  <aside
    class="bg-card border-border flex min-h-0 w-[200px] shrink-0 flex-col overflow-hidden border-r"
  >
    <div class="text-muted-foreground border-border border-b px-3 py-2 text-xs">
      流程大纲
    </div>
    <div class="min-h-0 flex-1 overflow-y-auto py-2">
      <button
        v-for="row in rows"
        :key="row.key"
        type="button"
        class="flex w-full items-center gap-1 truncate px-2 py-1 text-left text-xs transition-colors"
        :class="[
          row.selection ? 'hover:bg-muted/60' : 'cursor-default opacity-60',
          activeKey === row.key ? 'bg-primary/10 text-primary font-medium' : '',
        ]"
        :style="{ paddingLeft: `${8 + row.depth * 12}px` }"
        @click="handleSelect(row)"
      >
        <span
          v-if="row.error"
          class="size-1.5 shrink-0 rounded-full bg-red-500"
          aria-label="存在错误"
        />
        <span class="min-w-0 flex-1 truncate">{{ row.label }}</span>
      </button>
    </div>
  </aside>
</template>
