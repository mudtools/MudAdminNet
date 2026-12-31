import type { AiChatStreamChunk } from '@mud/contracts/ai';

import type {
  AgentDraftSaveOutcome,
  AgentPreviewPayload,
  useAgentDraftContext,
} from '../../composables/agent-draft-context';
import type { WorkflowEditorApi } from '../../composables/workflow-editor-types';

import { ref } from 'vue';

type DraftContext = ReturnType<typeof useAgentDraftContext>;

/** 编排保存经编辑页注入的同一保存队列，避免旁路状态机与重复请求 */
export async function saveOrchestrationQuietly(
  saveNow: (validate: boolean) => Promise<AgentDraftSaveOutcome>,
  t: (key: string) => string,
): Promise<boolean> {
  const outcome = await saveNow(false);
  if (!outcome.ok) {
    window.message.warning(t('pages.ai.agent.orchestrationRemoveNeedSave'));
    return false;
  }
  return true;
}

export function useOrchestrationTrial(options: {
  draft: DraftContext['draft'];
  editor: WorkflowEditorApi;
  saveNow: DraftContext['saveNow'];
  t: (key: string) => string;
}) {
  const { draft, editor, saveNow, t } = options;
  const sideTab = ref<'props' | 'trial'>('props');
  const trialEverOpened = ref(false);
  const trialReloadKey = ref(0);
  const trialPayload = ref<AgentPreviewPayload | null>(null);

  /** 画布节点试跑状态：running（运行中）/ done（已完成）/ failed（失败） */
  const trialNodeStates = ref<Record<string, 'done' | 'failed' | 'running'>>(
    {},
  );
  let runActive = false;

  function handleTrialStreamChunk(chunk: AiChatStreamChunk) {
    if (!runActive && chunk.phase === 'node_started') {
      trialNodeStates.value = {};
      runActive = true;
    }
    const nodeId = chunk.nodeId;
    if (nodeId && chunk.phase === 'node_started') {
      trialNodeStates.value = {
        ...trialNodeStates.value,
        [nodeId]: 'running',
      };
    } else if (nodeId && chunk.phase === 'node_finished') {
      trialNodeStates.value = { ...trialNodeStates.value, [nodeId]: 'done' };
    } else if (nodeId && chunk.phase === 'error') {
      trialNodeStates.value = { ...trialNodeStates.value, [nodeId]: 'failed' };
    }
    if (chunk.done) {
      const settled = { ...trialNodeStates.value };
      for (const key of Object.keys(settled)) {
        if (settled[key] === 'running') {
          settled[key] = 'done';
        }
      }
      trialNodeStates.value = settled;
      runActive = false;
    }
  }

  function resetTrialNodeStates() {
    trialNodeStates.value = {};
    runActive = false;
  }

  async function reloadTrial() {
    await editor.compile();
    if (editor.issues.value.length > 0) {
      window.message.warning(t('pages.ai.agent.orchestrationCompileBeforeRun'));
      return;
    }
    const saved = await saveOrchestrationQuietly(saveNow, t);
    if (!saved) {
      return;
    }
    draft.openPreview((payload) => {
      resetTrialNodeStates();
      trialPayload.value = payload;
      trialReloadKey.value += 1;
    });
  }

  async function openTrial() {
    sideTab.value = 'trial';
    trialEverOpened.value = true;
    await reloadTrial();
  }

  function activateTrialTab() {
    sideTab.value = 'trial';
    if (!trialPayload.value) {
      trialEverOpened.value = true;
      void reloadTrial();
    }
  }

  function resetTrial() {
    sideTab.value = 'props';
    trialEverOpened.value = false;
    trialReloadKey.value = 0;
    trialPayload.value = null;
    resetTrialNodeStates();
  }

  return {
    activateTrialTab,
    handleTrialStreamChunk,
    openTrial,
    reloadTrial,
    resetTrial,
    sideTab,
    trialEverOpened,
    trialNodeStates,
    trialPayload,
    trialReloadKey,
  };
}
