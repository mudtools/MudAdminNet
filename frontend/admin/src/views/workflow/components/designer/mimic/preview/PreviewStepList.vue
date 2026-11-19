<script setup lang="ts">
import type { PreviewRuntime } from '../composables/use-preview-model';
import type { FlowStep } from '../model/types';

import PreviewApprovalCard from './PreviewApprovalCard.vue';
import PreviewBranchBlock from './PreviewBranchBlock.vue';

defineOptions({ name: 'PreviewStepList' });

withDefaults(
  defineProps<{
    expanded?: boolean;
    nameMap?: Record<string, string>;
    runtime?: PreviewRuntime;
    steps: FlowStep[];
  }>(),
  { expanded: true, nameMap: () => ({}), runtime: undefined },
);
</script>

<template>
  <div class="flex flex-col">
    <template v-for="step in steps" :key="step.id">
      <template v-if="step.kind === 'approval'">
        <PreviewApprovalCard
          :expanded="expanded"
          :name-map="nameMap"
          :runtime="runtime?.nodes.get(step.id)"
          :step="step"
        />
      </template>
      <PreviewBranchBlock
        v-else
        :expanded="expanded"
        :runtime="runtime"
        :step="step"
      >
        <template #branch="{ branch }">
          <PreviewStepList
            :expanded="expanded"
            :name-map="nameMap"
            :runtime="runtime"
            :steps="branch.steps"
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
