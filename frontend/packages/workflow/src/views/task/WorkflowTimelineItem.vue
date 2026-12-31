<script setup lang="ts">
import type { WorkflowTimelineItemProjection } from '../../core/index.js';
import type { WorkflowAttachment } from '../api.js';

import { onScopeDispose, ref, watch } from 'vue';

import { formatDateTime } from '@mud/foundation';
import { Alert, Spin, Tag } from 'antdv-next';

import { useWorkflowContext } from '../context.js';

const props = defineProps<{
  item: WorkflowTimelineItemProjection;
}>();

const context = useWorkflowContext();
const attachments = ref<WorkflowAttachment[]>([]);
const loading = ref(false);
const error = ref('');
let token = 0;
let disposed = false;

async function loadAttachments(): Promise<void> {
  const ids = props.item.attachmentIds;
  const current = ++token;
  attachments.value = [];
  error.value = '';
  loading.value = false;
  if (ids.length === 0) return;
  const resolveAttachments = context.api.directory.resolveAttachments;
  if (!resolveAttachments) return;
  loading.value = true;
  try {
    const result = await resolveAttachments(ids);
    if (!disposed && current === token) attachments.value = result;
  } catch (cause) {
    if (!disposed && current === token) {
      error.value = cause instanceof Error ? cause.message : '附件加载失败';
    }
  } finally {
    if (!disposed && current === token) loading.value = false;
  }
}

onScopeDispose(() => {
  disposed = true;
  token += 1;
});

watch(
  () => props.item.attachmentIds.join(','),
  () => {
    void loadAttachments();
  },
  { immediate: true },
);
</script>

<template>
  <div class="space-y-2">
    <div class="flex flex-wrap items-center gap-2">
      <span class="font-medium text-[var(--ant-color-text)]">
        {{ item.nodeName || '流程节点' }}
      </span>
      <Tag v-if="item.targetNodeName" :bordered="false">
        流向 {{ item.targetNodeName }}
      </Tag>
      <span class="text-xs text-[var(--ant-color-text-tertiary)]">
        {{ item.flowStatusName || item.flowStatus || '—' }}
      </span>
    </div>
    <div class="text-xs text-[var(--ant-color-text-secondary)]">
      <span>办理人：{{ item.approverName || '系统' }}</span>
      <span class="mx-2">·</span>
      <span>{{ formatDateTime(item.createTime ?? undefined) || '—' }}</span>
      <span v-if="item.runDuration" class="mx-2">·</span>
      <span v-if="item.runDuration">耗时 {{ item.runDuration }}</span>
    </div>
    <div
      v-if="item.message"
      class="rounded-md bg-[var(--ant-color-fill-quaternary)] px-3 py-2 text-sm whitespace-pre-wrap text-[var(--ant-color-text-secondary)]"
    >
      {{ item.message }}
    </div>
    <div v-if="item.attachmentIds.length > 0" class="space-y-1">
      <Spin v-if="loading" size="small" />
      <Alert v-else-if="error" :message="error" show-icon type="warning" />
      <div v-else-if="attachments.length > 0" class="flex flex-wrap gap-2">
        <a
          v-for="file in attachments"
          :key="file.url"
          :href="file.url"
          class="text-xs text-[var(--ant-color-link)]"
          rel="noopener noreferrer"
          target="_blank"
        >
          {{ file.name }}
        </a>
      </div>
      <div v-else class="flex flex-wrap gap-2">
        <Tag
          v-for="fileId in item.attachmentIds"
          :key="fileId"
          :bordered="false"
        >
          {{ fileId }}
        </Tag>
      </div>
    </div>
  </div>
</template>
