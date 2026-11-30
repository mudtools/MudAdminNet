<script setup lang="ts">
import type { ApprovalStep, FlowDocument, FlowStep } from '@mud/workflow/core';

import { computed } from 'vue';

import {
  collaborativeWayLabel,
  formatNodeEventLabel,
  formBindingSummary,
  permissionSummary,
  voteSummary,
} from '@mud/workflow/core';
import { Tag } from 'antdv-next';

defineOptions({ name: 'PreviewDetail' });

const props = withDefaults(
  defineProps<{
    document: FlowDocument;
    nameMap?: Record<string, string>;
    step?: ApprovalStep | null;
  }>(),
  { step: null, nameMap: () => ({}) },
);

function findName(steps: FlowStep[], id: string): string {
  for (const step of steps) {
    if (step.kind === 'approval') {
      if (step.id === id) return step.name || step.id;
      continue;
    }
    for (const branch of step.branches) {
      const matched = findName(branch.steps, id);
      if (matched) return matched;
    }
  }
  return id;
}

const approvers = computed(() =>
  props.step ? permissionSummary(props.step.permissionFlag, props.nameMap) : '',
);
const nodeKind = computed(() => props.step?.nodeKind ?? 'approval');
const nodeKindLabel = computed(() => {
  switch (nodeKind.value) {
    case 'automation': {
      return '自动化';
    }
    case 'cc': {
      return '抄送人';
    }
    case 'recipient': {
      return '办理人';
    }
    case 'subProcess': {
      return '子流程';
    }
    default: {
      return '审批人';
    }
  }
});
const personLabel = computed(() =>
  nodeKind.value === 'cc'
    ? '抄送人'
    : nodeKind.value === 'recipient'
      ? '办理人'
      : '审批人',
);
const showPerson = computed(() =>
  ['approval', 'cc', 'recipient'].includes(nodeKind.value),
);
const voteText = computed(() => {
  if (!props.step) return '';
  return voteSummary(props.step.vote);
});
const rejectText = computed(() => {
  if (!props.step?.rejectTo) return '默认驳回至发起人';
  return `驳回至「${findName(props.document.steps, props.step.rejectTo)}」`;
});
const eventText = computed(() =>
  props.step ? formatNodeEventLabel(props.step.event) : '',
);
const extKeys = computed(() =>
  props.step?.ext ? Object.keys(props.step.ext).filter(Boolean) : [],
);
const stepFormSummary = computed(() =>
  formBindingSummary(
    props.step?.formBinding === undefined
      ? props.document.formBinding
      : props.step.formBinding,
  ),
);
</script>

<template>
  <div class="bg-card border-border h-full overflow-y-auto border-l p-3">
    <template v-if="step">
      <div class="flex items-center gap-2">
        <h3 class="text-sm font-semibold">
          {{ step.name || nodeKindLabel }}
        </h3>
        <Tag color="orange" class="!m-0">{{ nodeKindLabel }}</Tag>
      </div>
      <div class="mt-3 flex flex-col gap-2 text-xs">
        <div v-if="showPerson">
          <span class="text-muted-foreground">{{ personLabel }}：</span>
          <span>{{ approvers }}</span>
        </div>
        <div v-if="nodeKind === 'approval'">
          <span class="text-muted-foreground">多人审批：</span>
          <span>{{ collaborativeWayLabel(step.collaborativeWay) }}</span>
        </div>
        <div v-if="nodeKind === 'approval' && step.collaborativeWay === 'vote'">
          <span class="text-muted-foreground">票签策略：</span>
          <span>{{ voteText }}</span>
        </div>
        <div v-if="nodeKind === 'approval'">
          <span class="text-muted-foreground">驳回：</span>
          <span>{{ rejectText }}</span>
        </div>
        <div>
          <span class="text-muted-foreground">表单：</span>
          <span>{{ stepFormSummary }}</span>
        </div>
        <div v-if="step.listenerType">
          <span class="text-muted-foreground">监听器：</span>
          <span>{{ step.listenerType }} · {{ step.listenerPath }}</span>
        </div>
        <div v-if="eventText">
          <span class="text-muted-foreground">事件：</span>
          <span>{{ eventText }}</span>
        </div>
        <div v-if="extKeys.length > 0">
          <span class="text-muted-foreground">扩展属性：</span>
          <span>{{ extKeys.join('、') }}</span>
        </div>
      </div>
    </template>
    <template v-else>
      <h3 class="text-sm font-semibold">
        {{ document.flowName || '未命名流程' }}
      </h3>
      <div class="text-muted-foreground mt-2 text-xs">
        发起人：{{ document.applicant.name || '发起人' }} ·
        {{ document.applicant.permissionFlag?.length ?? 0 }} 条发起权限
      </div>
      <div class="text-muted-foreground mt-4 text-xs">
        点击左侧节点查看办理人、协作方式、票签、驳回与表单配置。
      </div>
    </template>
  </div>
</template>
