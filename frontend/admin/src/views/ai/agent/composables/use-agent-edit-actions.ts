import type { AiAgent } from '@/api/ai/agent/model';

import type { Ref } from 'vue';

import type {
  AgentDraftApi,
  AgentDraftForm,
  AgentDraftTranslate,
  AgentPreviewPayload,
} from './agent-draft-context';
import type { useAgentAutosave } from './use-agent-autosave';
import type { useAgentEditPage } from './use-agent-edit-page';

import { nextTick, ref } from 'vue';

import { aiAgentInfo } from '@/api/ai/agent';

import { publishAgent } from '../publish-action';
import { AGENT_EDIT_SECTIONS } from './use-agent-edit-page';

export interface AgentEditOrchestrationHandle {
  focusNode: (nodeId: string) => void;
  openTrial: () => Promise<void>;
  removeOrchestration: () => void;
}

export interface AgentEditActionsDeps {
  autosave: ReturnType<typeof useAgentAutosave>;
  draft: AgentDraftApi;
  form: AgentDraftForm;
  orchestrationRef: Ref<AgentEditOrchestrationHandle | undefined>;
  page: ReturnType<typeof useAgentEditPage>;
  previewOpen: (payload: AgentPreviewPayload) => void;
  t: AgentDraftTranslate;
  versionModalApi: {
    open: () => void;
    setData: (data: Record<string, unknown>) => void;
  };
}

/** 编辑页动作：视图切换定位、试聊与发布、版本历史会话刷新 */
export function useAgentEditActions(deps: AgentEditActionsDeps) {
  const {
    autosave,
    draft,
    form,
    orchestrationRef,
    page,
    previewOpen,
    t,
    versionModalApi,
  } = deps;
  const { dirty } = draft;
  const { router, setStep, setView } = page;
  const publishing = ref(false);

  /** 切视图前先冲刷自动保存，避免未落盘修改在视图切换时被覆盖 */
  async function changeView(next: 'config' | 'graph') {
    await autosave.flushAutosave();
    await setView(next);
  }

  /** 未映射项定位：切回配置视图并跳到对应分节 */
  async function handleLocate(sectionKey: string) {
    const index = AGENT_EDIT_SECTIONS.findIndex(
      (section) => section.key === sectionKey,
    );
    await changeView('config');
    if (index >= 0) {
      setStep(index);
    }
  }

  /** 发布阻断节点定位：切到编排视图并聚焦对应节点 */
  async function handleLocateNode(nodeId: string) {
    await changeView('graph');
    await nextTick();
    orchestrationRef.value?.focusNode(nodeId);
  }

  async function handleSave() {
    await autosave.performSave(true);
  }

  async function handlePreview(options?: {
    onTrialStream?: AgentPreviewPayload['onTrialStream'];
  }) {
    if (dirty.value && form.name.trim() && form.agentKey.trim()) {
      const outcome = await autosave.performSave(false);
      if (!outcome.ok) {
        return;
      }
    }
    draft.openPreview((payload) => {
      previewOpen({ ...payload, onTrialStream: options?.onTrialStream });
    });
  }

  function handleRemoveOrchestration() {
    orchestrationRef.value?.removeOrchestration();
  }

  async function handlePreviewEntry() {
    if (page.view.value === 'graph') {
      await orchestrationRef.value?.openTrial();
      return;
    }
    await handlePreview();
  }

  async function handlePublish() {
    publishing.value = true;
    try {
      const outcome = await autosave.performSave(true);
      if (!outcome.ok) {
        return;
      }
      const agentId = outcome.agentId ?? draft.currentAgentId.value;
      if (!agentId) {
        return;
      }
      const row: AiAgent | null = await aiAgentInfo(agentId);
      if (!row) {
        return;
      }
      await publishAgent(row, {
        onLocateNode: handleLocateNode,
        refresh: async () => {
          await page.reloadSession();
          autosave.markSaved();
        },
        router,
        t,
      });
    } finally {
      publishing.value = false;
    }
  }

  function handleVersions() {
    const agentId = draft.currentAgentId.value;
    if (!agentId) {
      return;
    }
    versionModalApi.setData({ agentId, name: form.name });
    versionModalApi.open();
  }

  async function handleVersionReload() {
    await page.reloadSession();
    autosave.markSaved();
  }

  async function handleRetryLoad() {
    await page.openFromRoute();
    autosave.markSaved();
  }

  async function handleWizardFinish() {
    await autosave.performSave(true);
  }

  return {
    changeView,
    handleLocate,
    handleLocateNode,
    handlePreview,
    handlePreviewEntry,
    handlePublish,
    handleRemoveOrchestration,
    handleRetryLoad,
    handleSave,
    handleVersionReload,
    handleVersions,
    handleWizardFinish,
    publishing,
  };
}
