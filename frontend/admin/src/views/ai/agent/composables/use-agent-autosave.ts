import type { Component } from 'vue';

import type {
  AgentDraftApi,
  AgentDraftForm,
  AgentDraftSaveOutcome,
  AgentDraftTranslate,
} from './agent-draft-context';

import {
  computed,
  onActivated,
  onBeforeUnmount,
  onDeactivated,
  onMounted,
  ref,
  watch,
} from 'vue';
import { onBeforeRouteLeave } from 'vue-router';

import {
  CheckCircleOutlined,
  EditOutlined,
  ExclamationCircleOutlined,
  LoadingOutlined,
} from '@antdv-next/icons';

export type AgentSaveState =
  'conflict' | 'failed' | 'saved' | 'saving' | 'unsaved';

export interface AgentAutosaveOptions {
  /** 新建时主键/名称未填全不自动保存，避免产生半成品草稿 */
  canAutosave: () => boolean;
  /** 新建首次保存成功后同步路由到正式编辑地址 */
  onCreated?: (outcome: AgentDraftSaveOutcome) => Promise<void>;
  t: AgentDraftTranslate;
}

/** 编辑页保存状态机：1.5s 防抖自动保存、乐观锁冲突停写、离开前二次确认 */
export function useAgentAutosave(
  form: AgentDraftForm,
  draft: AgentDraftApi,
  options: AgentAutosaveOptions,
) {
  const { canAutosave, onCreated, t } = options;
  const saveState = ref<AgentSaveState>('saved');
  let autosaveTimer: number | undefined;
  /** KeepAlive 激活态：停用页不调度/不触发自动保存 */
  const active = ref(true);

  const saveStateText = computed(() => {
    const map: Record<AgentSaveState, string> = {
      conflict: t('pages.ai.agent.editorSaveStatusConflict'),
      failed: t('pages.ai.agent.editorSaveStatusFailed'),
      saved: t('pages.ai.agent.editorSaveStatusSaved'),
      saving: t('pages.ai.agent.editorSaveStatusSaving'),
      unsaved: t('pages.ai.agent.editorSaveStatusUnsaved'),
    };
    return map[saveState.value];
  });

  const saveStateIcon = computed<Component>(() => {
    switch (saveState.value) {
      case 'conflict':
      case 'failed':
        return ExclamationCircleOutlined;
      case 'saving':
        return LoadingOutlined;
      case 'unsaved':
        return EditOutlined;
      default:
        return CheckCircleOutlined;
    }
  });

  function clearTimer() {
    if (autosaveTimer !== undefined) {
      window.clearTimeout(autosaveTimer);
      autosaveTimer = undefined;
    }
  }

  function markSaved() {
    saveState.value = 'saved';
  }

  async function performSave(
    validate: boolean,
  ): Promise<AgentDraftSaveOutcome> {
    clearTimer();
    saveState.value = 'saving';
    const outcome = await draft.saveDraft({ validate });
    if (!outcome.ok) {
      saveState.value = outcome.conflict ? 'conflict' : 'failed';
      if (outcome.conflict) {
        window.message.warning(t('pages.ai.agent.editorSaveStatusConflict'));
      }
      return outcome;
    }
    if (outcome.created && outcome.agentId) {
      await onCreated?.(outcome);
    }
    // 请求在途期间的表单改动不随本次保存并入基线，仍为脏态并继续自动保存
    if (draft.dirty.value) {
      saveState.value = 'unsaved';
      if (active.value) {
        scheduleAutosave();
      }
    } else {
      saveState.value = 'saved';
    }
    return outcome;
  }

  async function flushAutosave() {
    if (
      draft.loading.value ||
      draft.saving.value ||
      saveState.value === 'conflict' ||
      !draft.dirty.value ||
      !canAutosave()
    ) {
      return;
    }
    await performSave(false);
  }

  function scheduleAutosave() {
    clearTimer();
    if (!active.value) {
      return;
    }
    autosaveTimer = window.setTimeout(() => {
      autosaveTimer = undefined;
      void flushAutosave();
    }, 1500);
  }

  // 重新打开/切换草稿时丢弃旧防抖并复位保存状态，避免上一实体的冲突态阻塞新草稿保存
  watch(
    () => draft.loading.value,
    (loading) => {
      if (!loading) {
        return;
      }
      clearTimer();
      saveState.value = 'saved';
    },
  );

  watch(
    form,
    () => {
      if (
        draft.loading.value ||
        !draft.dirty.value ||
        saveState.value === 'conflict' ||
        saveState.value === 'saving'
      ) {
        return;
      }
      saveState.value = 'unsaved';
      scheduleAutosave();
    },
    { deep: true },
  );

  function handleBeforeUnload(event: BeforeUnloadEvent) {
    if (!draft.dirty.value) {
      return;
    }
    event.preventDefault();
    event.returnValue = '';
  }

  onMounted(() => {
    window.addEventListener('beforeunload', handleBeforeUnload);
  });

  onActivated(() => {
    active.value = true;
    if (draft.dirty.value && saveState.value !== 'conflict') {
      scheduleAutosave();
    }
  });

  onDeactivated(() => {
    active.value = false;
    clearTimer();
  });

  onBeforeUnmount(() => {
    clearTimer();
    window.removeEventListener('beforeunload', handleBeforeUnload);
  });

  onBeforeRouteLeave(async () => {
    clearTimer();
    if (!draft.dirty.value) {
      return true;
    }
    return new Promise<boolean>((resolve) => {
      window.modal.confirm({
        title: t('pages.ai.agent.editorUnsavedTitle'),
        content: t('pages.ai.agent.editorUnsavedContent'),
        okText: t('pages.ai.agent.editorUnsavedLeave'),
        cancelText: t('pages.ai.agent.continueEditing'),
        onCancel: () => resolve(false),
        onOk: async () => {
          // 冲突态下禁止离开时自动覆盖远端最新草稿，交由用户显式保存或放弃
          if (canAutosave() && saveState.value !== 'conflict') {
            await performSave(false);
          }
          resolve(true);
        },
      });
    });
  });

  return {
    flushAutosave,
    markSaved,
    performSave,
    saveState,
    saveStateIcon,
    saveStateText,
    scheduleAutosave,
  };
}
