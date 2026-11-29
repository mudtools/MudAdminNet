<script setup lang="ts">
import type { ListenerVo } from '@/api/workflow/designer/model';
import type { ListenerRow } from '@mud/workflow/core';

import { computed, onMounted, ref, watch } from 'vue';

import { listenerList } from '@/api/workflow/designer';
import { downloadByData } from '@/utils/file/download';
import {
  joinListenerPath,
  joinListenerType,
  parseListenerRows,
  serializeDocument,
} from '@mud/workflow/core';
import { Button, Tag } from 'antdv-next';

import DesignerCapabilityDialog from '../../designer-capability-dialog.vue';
import ListenerRows from '../../property/listener-rows.vue';
import { useFlowEditor } from '../composables/use-flow-editor';

defineOptions({ name: 'FlowAdvancedPanel' });

const editor = useFlowEditor();
const document = editor.document;
const listeners = ref<ListenerVo[]>([]);

const rows = ref<ListenerRow[]>(
  parseListenerRows(document.value.listenerType, document.value.listenerPath),
);
if (rows.value.length === 0) rows.value = [{}];

const statusText = computed(() => {
  const status = document.value.definitionStatus;
  if (status === 'published') return '已发布';
  if (status === 'invalid') return '已失效';
  if (status === 'draft') return '草稿';
  if (document.value.isPublish === 1) return '已发布';
  if (document.value.isPublish === 9) return '已失效';
  return '未发布';
});
const statusColor = computed(() => {
  if (document.value.definitionStatus === 'published') return 'green';
  if (document.value.definitionStatus === 'invalid') return 'red';
  return 'default';
});

watch(
  rows,
  (value) => {
    editor.commit(
      (draft) => {
        draft.listenerType = joinListenerType(value) || undefined;
        draft.listenerPath = joinListenerPath(value) || undefined;
      },
      { historyKey: 'flow.listener' },
    );
  },
  { deep: true },
);

onMounted(async () => {
  try {
    listeners.value = await listenerList();
  } catch {
    listeners.value = [];
  }
});

function downloadJson() {
  const json = JSON.stringify(serializeDocument(document.value), null, 2);
  downloadByData(
    new Blob([json], { type: 'application/json' }),
    `${document.value.flowName || 'flow'}.json`,
  );
}
</script>

<template>
  <div class="mx-auto flex w-full max-w-[720px] flex-col gap-5 px-4 py-6">
    <div class="flex items-center justify-between">
      <h3 class="text-sm font-semibold">高级设置</h3>
      <Tag :color="statusColor">
        {{ statusText }}
      </Tag>
    </div>

    <section class="flex flex-col gap-2">
      <span class="text-xs font-medium">流程监听器</span>
      <ListenerRows
        :rows="rows"
        :disabled="editor.disabled"
        :listeners="listeners"
      />
    </section>

    <section class="flex flex-col gap-1">
      <span class="text-xs font-medium">版本信息</span>
      <div class="text-muted-foreground text-xs">
        定义 ID：{{ document.id || '保存后生成' }} · 当前版本：{{
          document.version || '-'
        }}
        · 状态：{{ statusText }} · 可编辑：{{
          document.canEdit ? '是' : '否'
        }}
        · 设计 revision：{{ document.designRevision }}
      </div>
    </section>

    <section class="flex flex-wrap items-center gap-2">
      <span class="text-xs font-medium">快捷操作</span>
      <Button size="small" @click="downloadJson">下载 JSON</Button>
      <DesignerCapabilityDialog />
    </section>
  </div>
</template>
