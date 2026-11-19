<script setup lang="ts">
import type { InsertKind } from '../model/types';

import { ApartmentOutlined, UserOutlined } from '@antdv-next/icons';
import { Button } from 'antdv-next';

defineOptions({ name: 'AddStepPopover' });

defineProps<{ disabled?: boolean }>();

const emit = defineEmits<{ select: [InsertKind] }>();

const options: { icon: any; kind: InsertKind; label: string; tip: string }[] = [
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
      :disabled="disabled"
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
