<script setup lang="ts">
import type {
  ApprovalStep,
  FlowStep,
  PreviewRuntime,
} from '@mud/workflow/core';

import type { AttachmentResolver, HandlerNameResolver } from './types';

import PreviewApprovalCard from './PreviewApprovalCard.vue';
import PreviewBranchBlock from './PreviewBranchBlock.vue';

defineOptions({ name: 'PreviewStepList' });

withDefaults(
  defineProps<{
    /** 嵌套深度：仅顶层分支使用横向泳道 */
    depth?: number;
    expanded?: boolean;
    nameMap?: Record<string, string>;
    resolveAttachments?: AttachmentResolver;
    resolveHandlerNames?: HandlerNameResolver;
    runtime?: PreviewRuntime;
    selectable?: boolean;
    selectedId?: null | string;
    steps: FlowStep[];
  }>(),
  {
    depth: 0,
    expanded: true,
    nameMap: () => ({}),
    runtime: undefined,
    selectable: false,
    selectedId: null,
  },
);

const emit = defineEmits<{ select: [step: ApprovalStep] }>();
</script>

<template>
  <div class="flex flex-col">
    <template v-for="step in steps" :key="step.id">
      <template v-if="step.kind === 'approval'">
        <PreviewApprovalCard
          :expanded="expanded"
          :name-map="nameMap"
          :resolve-attachments="resolveAttachments"
          :runtime="runtime?.nodes.get(step.id)"
          :selectable="selectable"
          :selected="selectedId === step.id"
          :step="step"
          @select="(target: ApprovalStep) => emit('select', target)"
        />
      </template>
      <PreviewBranchBlock
        v-else
        :depth="depth"
        :expanded="expanded"
        :runtime="runtime"
        :step="step"
      >
        <template #branch="{ branch }">
          <PreviewStepList
            :depth="depth + 1"
            :expanded="expanded"
            :name-map="nameMap"
            :resolve-attachments="resolveAttachments"
            :resolve-handler-names="resolveHandlerNames"
            :runtime="runtime"
            :selectable="selectable"
            :selected-id="selectedId"
            :steps="branch.steps"
            @select="(target: ApprovalStep) => emit('select', target)"
          />
        </template>
      </PreviewBranchBlock>
      <div class="bg-border mx-auto h-4 w-px" />
    </template>
    <div
      v-if="steps.length === 0"
      class="text-muted-foreground py-2 text-center text-xs"
    >
      暂无步骤
    </div>
  </div>
</template>
