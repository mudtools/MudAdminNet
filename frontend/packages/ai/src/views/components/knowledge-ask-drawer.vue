<script setup lang="ts">
import type { ID } from '@mud/contracts';

import type { AiDialogPlatform } from '../types';

import { Drawer } from 'antdv-next';

import AiDialog from '../ai-dialog.vue';

/**
 * 库内问答抽屉：把当前知识库锁定为作用域并嵌入共享对话面板。
 * 平台能力由调用方注入，缺省时不渲染对话本体。
 */
const props = defineProps<{
  open: boolean;
  platform?: AiDialogPlatform;
  target: null | { id: ID; name: string };
}>();

const emit = defineEmits<{
  'update:open': [value: boolean];
}>();
</script>

<template>
  <Drawer
    v-if="props.target"
    :open="props.open"
    :size="900"
    destroy-on-close
    placement="right"
    :title="`向「${props.target.name}」提问`"
    @close="emit('update:open', false)"
  >
    <div class="h-[calc(100vh_-_140px)] min-h-0">
      <AiDialog
        v-if="props.platform"
        :key="String(props.target.id)"
        embedded
        :knowledge-base-id="props.target.id"
        :platform="props.platform"
        :scope-name="props.target.name"
        :show-session-sidebar="false"
      />
    </div>
  </Drawer>
</template>
