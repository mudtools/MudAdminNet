<!--
  本地草稿弹层：prompt 模式（继续填写 / 重新填写 / 删除）；
  confirm 模式用于草稿表单版本失配时二选一（按新版本继续 / 清空重填）。
-->
<script setup lang="ts">
import { computed } from 'vue';

import { Alert, Button, Modal } from 'antdv-next';

const props = withDefaults(
  defineProps<{
    mode?: 'confirm' | 'prompt';
    open: boolean;
    stale?: boolean;
    title: string;
    updatedAt: number;
  }>(),
  {
    mode: 'prompt',
    stale: false,
  },
);

const emit = defineEmits<{
  continue: [];
  discard: [];
  restart: [];
  'update:open': [open: boolean];
}>();

const timeText = computed(() =>
  props.updatedAt > 0 ? new Date(props.updatedAt).toLocaleString() : '时间未知',
);
</script>

<template>
  <Modal
    :footer="null"
    :mask-closable="false"
    :open="open"
    :title="mode === 'confirm' ? '旧版本草稿处理' : '发现未提交的本地草稿'"
    width="420px"
    @update:open="emit('update:open', $event)"
  >
    <Alert
      :message="`《${title || '未命名流程'}》于 ${timeText} 保存`"
      :type="stale ? 'warning' : 'info'"
      class="mb-3"
      show-icon
    />
    <p v-if="mode === 'confirm'" class="text-muted-foreground mb-3 text-xs">
      该草稿基于旧版本表单，字段可能已变化；请选择按新版本继续或清空重填。
    </p>
    <p v-else-if="stale" class="text-muted-foreground mb-3 text-xs">
      该草稿基于旧版本表单，字段可能已变化；建议重新填写。
    </p>
    <div class="flex flex-wrap justify-end gap-2">
      <template v-if="mode === 'confirm'">
        <Button danger @click="emit('discard')">清空重填</Button>
        <Button type="primary" @click="emit('continue')">按新版本继续</Button>
      </template>
      <template v-else>
        <Button danger @click="emit('discard')">删除草稿</Button>
        <Button @click="emit('restart')">重新填写</Button>
        <Button type="primary" @click="emit('continue')">继续填写</Button>
      </template>
    </div>
  </Modal>
</template>
