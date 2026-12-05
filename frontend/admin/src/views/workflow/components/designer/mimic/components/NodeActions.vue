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
      :aria-label="$t('pages.workflow.mimic.nodeActions.aria')"
      class="opacity-60 hover:opacity-100"
      :disabled="disabled"
      @click.stop
    >
      <template #icon><MoreOutlined /></template>
    </Button>
    <template #content>
      <div class="flex flex-col gap-1" @click.stop>
        <Button type="text" size="small" @click="run('duplicate')">
          {{ $t('pages.workflow.mimic.nodeActions.duplicate') }}
        </Button>
        <Button type="text" size="small" :disabled="!canUp" @click="run('up')">
          {{ $t('pages.workflow.mimic.nodeActions.up') }}
        </Button>
        <Button
          type="text"
          size="small"
          :disabled="!canDown"
          @click="run('down')"
        >
          {{ $t('pages.workflow.mimic.nodeActions.down') }}
        </Button>
        <Button type="text" danger size="small" @click="run('remove')">
          {{ $t('pages.workflow.mimic.nodeActions.remove') }}
        </Button>
      </div>
    </template>
  </Popover>
</template>
