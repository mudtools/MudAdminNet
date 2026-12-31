<!--
  发起前流程预览：拉取脱敏 DefJson → parseDefinition → FlowPreviewList（只读）。
  办理人名称回显复用表单运行期 resolveHandlers。
-->
<script setup lang="ts">
import type { FlowDocument } from '../../../core/index.js';

import { ref, watch } from 'vue';

import { Alert, Modal, Spin } from 'antdv-next';

import { parseDefinition } from '../../../core/index.js';
import { useAsyncGuard } from '../../composables/async-guard.js';
import { useWorkflowContext } from '../../context.js';
import FlowPreviewList from '../../preview/FlowPreviewList.vue';

const props = defineProps<{
  definitionId?: string;
  open: boolean;
}>();

const emit = defineEmits<{ 'update:open': [open: boolean] }>();

const context = useWorkflowContext();
const loading = ref(false);
const error = ref('');
const document = ref<FlowDocument>();
const guard = useAsyncGuard();

watch(
  () => [props.open, props.definitionId] as const,
  async ([open, definitionId]) => {
    if (!open || !definitionId) {
      guard.next();
      loading.value = false;
      return;
    }
    const current = guard.next();
    loading.value = true;
    error.value = '';
    document.value = undefined;
    try {
      const def = await context.api.start.preview(definitionId);
      if (!guard.isCurrent(current)) return;
      document.value = parseDefinition(def);
    } catch (cause) {
      if (guard.isCurrent(current)) {
        error.value =
          cause instanceof Error ? cause.message : '流程预览加载失败';
      }
    } finally {
      if (guard.isCurrent(current)) loading.value = false;
    }
  },
  { immediate: true },
);

async function resolveHandlerNames(storageIds: string[]) {
  return context.api.form.resolveHandlers(storageIds);
}
</script>

<template>
  <Modal
    :footer="null"
    :open="open"
    title="流程预览"
    width="720px"
    @update:open="emit('update:open', $event)"
  >
    <Spin :spinning="loading">
      <Alert v-if="error" :message="error" show-icon type="error" />
      <FlowPreviewList
        v-else-if="document"
        :document="document"
        :resolve-handler-names="resolveHandlerNames"
        status-text="发起前预览"
      />
    </Spin>
  </Modal>
</template>
