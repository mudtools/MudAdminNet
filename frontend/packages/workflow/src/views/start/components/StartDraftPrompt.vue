<!--
  发现草稿三选弹层：继续填写 / 重新填写 / 删除。
  仅当草稿的 formVersionId 与当前详情不一致时标注「旧版本表单」。
-->
<script setup lang="ts">
import { computed } from 'vue';

import { Alert, Button, Modal } from 'antdv-next';

const props = defineProps<{
  open: boolean;
  stale?: boolean;
  title: string;
  updatedAt: number;
}>();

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
    title="发现未提交的本地草稿"
    width="420px"
    @update:open="emit('update:open', $event)"
  >
    <Alert
      :message="`《${title || '未命名流程'}》于 ${timeText} 保存`"
      :type="stale ? 'warning' : 'info'"
      class="mb-3"
      show-icon
    />
    <p v-if="stale" class="text-muted-foreground mb-3 text-xs">
      该草稿基于旧版本表单，字段可能已变化；建议重新填写。
    </p>
    <div class="flex flex-wrap justify-end gap-2">
      <Button danger @click="emit('discard')">删除草稿</Button>
      <Button @click="emit('restart')">重新填写</Button>
      <Button type="primary" @click="emit('continue')">继续填写</Button>
    </div>
  </Modal>
</template>
