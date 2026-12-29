<script setup lang="ts">
import { h } from 'vue';

import {
  DeleteOutlined,
  DownloadOutlined,
  PlusOutlined,
  SyncOutlined,
  UploadOutlined,
} from '@antdv-next/icons';
import { Button, Tooltip } from 'antdv-next';

import { useDocumentsPanelContext } from '../composables/documents-panel-context';

defineOptions({ name: 'AiKnowledgeDocumentsToolbar' });

const ctx = useDocumentsPanelContext();
</script>

<template>
  <div>
    <Tooltip v-if="ctx.canUpload" :title="ctx.uploadDisabledReason">
      <span>
        <Button
          :disabled="ctx.uploadDisabled"
          :icon="h(UploadOutlined)"
          type="primary"
          @click="ctx.openUploadModal"
        >
          {{
            ctx.uploadActiveCount > 0
              ? $t('pages.ai.knowledge.uploadQueueActive', {
                  count: ctx.uploadActiveCount,
                })
              : $t('pages.ai.knowledge.uploadDocument')
          }}
        </Button>
      </span>
    </Tooltip>
    <Tooltip :title="ctx.importDisabledReason">
      <span>
        <Button
          :disabled="!ctx.canImportFromCenter"
          :icon="h(PlusOutlined)"
          @click="ctx.openPicker"
        >
          {{ $t('pages.ai.knowledge.importFromDocumentCenter') }}
        </Button>
      </span>
    </Tooltip>
    <Button
      v-if="ctx.canExportDocuments"
      :icon="h(DownloadOutlined)"
      :loading="ctx.exportingDocuments"
      @click="ctx.handleExportDocuments"
    >
      {{ $t('pages.ai.knowledge.exportDocuments') }}
    </Button>
    <Button
      :disabled="ctx.selectedRows.length === 0 || !ctx.canReprocess"
      :icon="h(SyncOutlined)"
      @click="ctx.batch.handleBatchReprocess"
    >
      {{ $t('pages.ai.knowledge.batchReprocess') }}
    </Button>
    <Button
      v-access:code="['ai:knowledge:document:remove']"
      danger
      :disabled="ctx.selectedRows.length === 0 || !ctx.canRemoveDocument"
      :icon="h(DeleteOutlined)"
      @click="ctx.batch.handleBatchRemove"
    >
      {{ $t('pages.ai.knowledge.batchRemove') }}
    </Button>
  </div>
</template>
