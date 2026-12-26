import type {
  AgentPreviewPayload,
  useAgentDraftContext,
} from '../../composables/agent-draft-context';
import type { WorkflowEditorApi } from '../../composables/workflow-editor-types';

import { ref } from 'vue';

type DraftContext = ReturnType<typeof useAgentDraftContext>;

export async function saveOrchestrationQuietly(
  draft: DraftContext['draft'],
  t: (key: string) => string,
): Promise<boolean> {
  const outcome = await draft.saveDraft({
    close: false,
    publishGuide: false,
    validate: false,
  });
  if (!outcome.ok) {
    window.message.warning(t('pages.ai.agent.orchestrationRemoveNeedSave'));
    return false;
  }
  return true;
}

export function useOrchestrationTrial(options: {
  draft: DraftContext['draft'];
  editor: WorkflowEditorApi;
  t: (key: string) => string;
}) {
  const { draft, editor, t } = options;
  const sideTab = ref<'props' | 'trial'>('props');
  const trialEverOpened = ref(false);
  const trialReloadKey = ref(0);
  const trialPayload = ref<AgentPreviewPayload | null>(null);

  async function reloadTrial() {
    await editor.compile();
    if (editor.issues.value.length > 0) {
      window.message.warning(t('pages.ai.agent.orchestrationCompileBeforeRun'));
      return;
    }
    const saved = await saveOrchestrationQuietly(draft, t);
    if (!saved) {
      return;
    }
    draft.openPreview((payload) => {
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
    trialPayload.value = null;
  }

  return {
    activateTrialTab,
    openTrial,
    reloadTrial,
    resetTrial,
    sideTab,
    trialEverOpened,
    trialPayload,
    trialReloadKey,
  };
}
