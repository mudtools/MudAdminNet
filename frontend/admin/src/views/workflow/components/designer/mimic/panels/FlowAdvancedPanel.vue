<script setup lang="ts">
import type { ListenerVo } from '@/api/workflow/designer/model';
import type { ListenerRow } from '@mud/workflow/core';

import { computed, onMounted, ref, watch } from 'vue';

import { listenerList } from '@/api/workflow/designer';
import { downloadByData } from '@/utils/file/download';
import { useI18n } from '@mud/ui/locales';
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

const { t } = useI18n() as unknown as {
  t: (key: string, args?: Record<string, unknown>) => string;
};

const editor = useFlowEditor();
const document = editor.document;
const listeners = ref<ListenerVo[]>([]);

const rows = ref<ListenerRow[]>(
  parseListenerRows(document.value.listenerType, document.value.listenerPath),
);
if (rows.value.length === 0) rows.value = [{}];

const statusText = computed(() => {
  const status = document.value.definitionStatus;
  if (status === 'published') return t('pages.workflow.mimic.status.published');
  if (status === 'invalid') return t('pages.workflow.mimic.status.invalid');
  if (status === 'draft') return t('pages.workflow.mimic.status.draft');
  if (document.value.isPublish === 1)
    return t('pages.workflow.mimic.status.published');
  if (document.value.isPublish === 9)
    return t('pages.workflow.mimic.status.invalid');
  return t('pages.workflow.mimic.status.unpublished');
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
      <h3 class="text-sm font-semibold">
        {{ $t('pages.workflow.mimic.flowAdvanced.title') }}
      </h3>
      <Tag :color="statusColor">
        {{ statusText }}
      </Tag>
    </div>

    <section class="flex flex-col gap-2">
      <span class="text-xs font-medium">{{
        $t('pages.workflow.mimic.flowAdvanced.listener')
      }}</span>
      <ListenerRows
        :rows="rows"
        :disabled="editor.disabled"
        :listeners="listeners"
      />
    </section>

    <section class="flex flex-col gap-1">
      <span class="text-xs font-medium">{{
        $t('pages.workflow.mimic.flowAdvanced.versionInfo')
      }}</span>
      <div class="text-muted-foreground text-xs">
        {{
          $t('pages.workflow.mimic.flowAdvanced.definitionId', {
            value:
              document.id ||
              $t('pages.workflow.mimic.releasePanel.generatedAfterSave'),
          })
        }}
        ·
        {{
          $t('pages.workflow.mimic.flowAdvanced.currentVersion', {
            value: document.version || '-',
          })
        }}
        ·
        {{
          $t('pages.workflow.mimic.flowAdvanced.status', { value: statusText })
        }}
        ·
        {{
          $t('pages.workflow.mimic.flowAdvanced.editable', {
            value: document.canEdit
              ? $t('pages.workflow.mimic.flowAdvanced.yes')
              : $t('pages.workflow.mimic.flowAdvanced.no'),
          })
        }}
        ·
        {{
          $t('pages.workflow.mimic.flowAdvanced.revision', {
            value: document.designRevision,
          })
        }}
      </div>
    </section>

    <section class="flex flex-wrap items-center gap-2">
      <span class="text-xs font-medium">{{
        $t('pages.workflow.mimic.flowAdvanced.quickActions')
      }}</span>
      <Button size="small" @click="downloadJson">{{
        $t('pages.workflow.mimic.flowAdvanced.downloadJson')
      }}</Button>
      <DesignerCapabilityDialog />
    </section>
  </div>
</template>
