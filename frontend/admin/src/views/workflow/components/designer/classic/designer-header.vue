<script setup lang="ts">
import {
  FormOutlined,
  PartitionOutlined,
  SaveOutlined,
} from '@antdv-next/icons';
import { Button, Tooltip } from 'antdv-next';

import DesignerCapabilityDialog from '../designer-capability-dialog.vue';

defineOptions({ name: 'DesignerHeader' });

withDefaults(
  defineProps<{
    /** 当前步骤索引（0=基础信息 1=流程设计） */
    activeStep: number;
    disabled?: boolean;
    flowName?: string;
  }>(),
  { disabled: false, flowName: '' },
);

const emit = defineEmits<{
  (e: 'save'): void;
  (e: 'stepClick', index: number): void;
}>();

const steps = [
  { title: '基础信息', icon: FormOutlined },
  { title: '流程设计', icon: PartitionOutlined },
];
</script>

<template>
  <div
    class="flex h-12 shrink-0 items-center justify-between border-b border-[var(--wf-border-light,#f0f0f0)] bg-[var(--wf-bg-white,#fff)] px-4"
  >
    <div class="min-w-0 flex-1">
      <Tooltip :title="flowName || '未命名流程'" placement="bottom">
        <div
          class="truncate text-sm font-semibold text-[var(--wf-text-primary,#333)]"
        >
          {{ flowName || '未命名流程' }}
        </div>
      </Tooltip>
    </div>
    <div class="flex items-center gap-1">
      <div
        v-for="(step, index) in steps"
        :key="index"
        class="flex cursor-pointer items-center gap-1.5 rounded-md px-4 py-1.5 text-sm transition-colors"
        :class="
          activeStep === index
            ? 'bg-[var(--wf-primary-light,#e6f4ff)] font-medium text-[var(--wf-primary,#1677ff)]'
            : 'text-[var(--wf-text-regular,#666)] hover:bg-black/5'
        "
        @click="emit('stepClick', index)"
      >
        <component :is="step.icon" />
        <span>{{ step.title }}</span>
      </div>
    </div>
    <div class="flex flex-1 items-center justify-end gap-2">
      <DesignerCapabilityDialog />
      <Button v-if="!disabled" type="primary" @click="emit('save')">
        <template #icon><SaveOutlined /></template>
        保存
      </Button>
    </div>
  </div>
</template>
