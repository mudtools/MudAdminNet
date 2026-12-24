<script setup lang="ts">
import type { AiChatCitation } from '@mud/contracts/ai';

import type { SessionSidebarBindings } from '../ai-dialog/sidebar-bindings';
import type { AiDocumentSavePayload } from '../types';

import { Drawer } from 'antdv-next';

import ChatCitationModal from './chat-citation-modal.vue';
import ConsentDialog from './consent-dialog.vue';
import DocumentSaveDialog from './document-save-dialog.vue';
import SessionSidebar from './session-sidebar.vue';

/**
 * 对话壳的浮层集合：历史会话抽屉 + 附件授权 + 存为文档 + 引用详情。
 * 纯粹透传 props/events，避免壳模板被弹层细节继续抬高结构预算。
 */
defineProps<{
  activeCitation: AiChatCitation | null;
  citationOpen: boolean;
  consentOpen: boolean;
  consentSaving: boolean;
  historyOpen: boolean;
  saveDialogBusy: boolean;
  saveDialogMarkdown: string;
  saveDialogOpen: boolean;
  saveDialogTitle: string;
  sessionSidebarBindings: SessionSidebarBindings;
}>();

const emit = defineEmits<{
  cancelConsent: [];
  cancelSave: [];
  closeHistory: [];
  confirmConsent: [];
  confirmSave: [payload: AiDocumentSavePayload];
  'update:citationOpen': [open: boolean];
}>();
</script>

<template>
  <!-- 页面外层 transition 要求单根：容器不参与布局（display: contents） -->
  <div class="overlays">
    <Drawer
      :open="historyOpen"
      placement="left"
      size="min(280px, 80vw)"
      title="历史会话"
      @close="emit('closeHistory')"
    >
      <SessionSidebar v-bind="sessionSidebarBindings" />
    </Drawer>

    <ConsentDialog
      :loading="consentSaving"
      :open="consentOpen"
      @cancel="emit('cancelConsent')"
      @confirm="emit('confirmConsent')"
    />
    <DocumentSaveDialog
      :default-title="saveDialogTitle"
      :loading="saveDialogBusy"
      :markdown="saveDialogMarkdown"
      :open="saveDialogOpen"
      @cancel="emit('cancelSave')"
      @confirm="emit('confirmSave', $event)"
    />
    <ChatCitationModal
      :open="citationOpen"
      :citation="activeCitation"
      @update:open="emit('update:citationOpen', $event)"
    />
  </div>
</template>

<style scoped>
.overlays {
  display: contents;
}
</style>
