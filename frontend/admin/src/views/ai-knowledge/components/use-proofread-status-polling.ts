import type { AiKnowledgeProofreadWorkspace } from '@/api/ai/knowledge/model';
import type { ID } from '@/api/common';

import type { Ref } from 'vue';

import { onBeforeUnmount, watch } from 'vue';

import { aiKnowledgeProofreadStatus } from '@/api/ai/knowledge';

export interface ProofreadStatusPollingOptions {
  documentId: Ref<ID>;
  knowledgeId: Ref<ID>;
  open: Ref<boolean>;
  workspace: Ref<AiKnowledgeProofreadWorkspace | null>;
}

/** 校对抽屉状态轮询：同步中 3 秒紧跟、失败退化 15 秒、空闲 60 秒心跳，关闭即停。 */
export function useProofreadStatusPolling(
  options: ProofreadStatusPollingOptions,
) {
  const { documentId, knowledgeId, open, workspace } = options;
  let statusTimer: null | ReturnType<typeof setTimeout> = null;

  function stopStatusPolling() {
    if (statusTimer) {
      clearTimeout(statusTimer);
      statusTimer = null;
    }
  }

  async function loadStatus() {
    if (!open.value || document.hidden || !workspace.value) {
      return null;
    }
    const targetDocumentId = documentId.value;
    try {
      const status = await aiKnowledgeProofreadStatus(
        knowledgeId.value,
        targetDocumentId,
      );
      if (!open.value || documentId.value !== targetDocumentId) {
        return null;
      }
      workspace.value = { ...workspace.value, ...status };
      return status;
    } catch {
      return null;
    }
  }

  function scheduleStatusRefresh(delay: number) {
    stopStatusPolling();
    statusTimer = setTimeout(() => {
      statusTimer = null;
      void runStatusTick();
    }, delay);
  }

  async function runStatusTick() {
    if (!open.value || !workspace.value) {
      return;
    }
    if (document.hidden) {
      scheduleStatusRefresh(15_000);
      return;
    }
    const status = await loadStatus();
    if (!open.value) {
      return;
    }
    if (status === null) {
      scheduleStatusRefresh(15_000);
      return;
    }
    const syncing =
      status.proofreadSyncStatus === 'pending' ||
      status.proofreadSyncStatus === 'processing' ||
      status.proofreadSyncStatus === 'syncing';
    scheduleStatusRefresh(syncing ? 3_000 : 60_000);
  }

  watch(open, (visible) => {
    if (!visible) {
      stopStatusPolling();
    }
  });
  onBeforeUnmount(stopStatusPolling);

  return { scheduleStatusRefresh, stopStatusPolling };
}
