<script setup lang="ts">
import { MoreOutlined } from '@antdv-next/icons';
import { Button, Popover } from 'antdv-next';

defineOptions({ name: 'NodeActions' });

withDefaults(
  defineProps<{
    canDown?: boolean;
    canUp?: boolean;
    disabled?: boolean;
  }>(),
  {
    canDown: true,
    canUp: true,
    disabled: false,
  },
);

const emit = defineEmits<{
  down: [];
  duplicate: [];
  remove: [];
  up: [];
}>();

function run(action: 'down' | 'duplicate' | 'remove' | 'up') {
  if (action === 'duplicate') emit('duplicate');
  else if (action === 'up') emit('up');
  else if (action === 'down') emit('down');
  else emit('remove');
}
</script>

<template>
  <Popover trigger="click" placement="bottomRight">
    <Button
      type="text"
      size="small"
      aria-label="节点操作"
      class="opacity-60 hover:opacity-100"
      :disabled="disabled"
      @click.stop
    >
      <template #icon><MoreOutlined /></template>
    </Button>
    <template #content>
      <div class="flex flex-col gap-1" @click.stop>
        <Button type="text" size="small" @click="run('duplicate')">
          复制节点
        </Button>
        <Button type="text" size="small" :disabled="!canUp" @click="run('up')">
          上移
        </Button>
        <Button
          type="text"
          size="small"
          :disabled="!canDown"
          @click="run('down')"
        >
          下移
        </Button>
        <Button type="text" danger size="small" @click="run('remove')">
          删除节点
        </Button>
      </div>
    </template>
  </Popover>
</template>
