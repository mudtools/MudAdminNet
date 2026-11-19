<script setup lang="ts">
import type { InsertKind } from '../model/types';

import { computed } from 'vue';

import { ApartmentOutlined, UserOutlined } from '@antdv-next/icons';
import { Button } from 'antdv-next';

defineOptions({ name: 'AddStepPopover' });

const props = withDefaults(
  defineProps<{ allowParallelBranch?: boolean; disabled?: boolean }>(),
  { allowParallelBranch: false, disabled: false },
);

const emit = defineEmits<{ select: [InsertKind] }>();

const allOptions: {
  icon: any;
  kind: InsertKind;
  label: string;
  tip: string;
}[] = [
  {
    icon: UserOutlined,
    kind: 'approval',
    label: '审批人',
    tip: '新增审批节点',
  },
  {
    icon: ApartmentOutlined,
    kind: 'serial',
    label: '条件分支',
    tip: '按条件互斥流转',
  },
  {
    icon: ApartmentOutlined,
    kind: 'parallel',
    label: '并行分支',
    tip: '所有分支同时执行',
  },
  {
    icon: ApartmentOutlined,
    kind: 'inclusive',
    label: '包含分支',
    tip: '满足条件的分支执行',
  },
];

// 并行/包含分支只能作为流程最后一步且不能被嵌套：
// 其余位置仍展示入口但禁用，避免用户误以为功能缺失。
const options = computed(() =>
  allOptions.map((option) => ({
    ...option,
    disabled:
      (option.kind === 'parallel' || option.kind === 'inclusive') &&
      !props.allowParallelBranch,
    tip:
      (option.kind === 'parallel' || option.kind === 'inclusive') &&
      !props.allowParallelBranch
        ? '仅支持添加到流程末尾'
        : option.tip,
  })),
);

function handleSelect(kind: InsertKind) {
  emit('select', kind);
}
</script>

<template>
  <div class="flex w-[180px] flex-col gap-1">
    <Button
      v-for="option in options"
      :key="option.kind"
      type="text"
      class="!h-auto !justify-start !px-2 !py-2"
      :disabled="disabled || option.disabled"
      @click="handleSelect(option.kind)"
    >
      <template #icon>
        <component :is="option.icon" />
      </template>
      <span class="flex flex-col items-start">
        <span class="text-sm">{{ option.label }}</span>
        <span class="text-muted-foreground text-xs">{{ option.tip }}</span>
      </span>
    </Button>
  </div>
</template>
