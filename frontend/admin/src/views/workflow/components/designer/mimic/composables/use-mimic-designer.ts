import type { FieldReference } from '@mud/workflow/core';

import type { FlowEditorContext } from './use-flow-editor';

import { computed, ref } from 'vue';

import { useAccess } from '@/components/access';
import { useI18n } from '@mud/ui/locales';

import { useFlowChrome } from './use-flow-chrome';
import { useFlowClipboard } from './use-flow-clipboard';
import { useFlowDefinition } from './use-flow-definition';
import { useFlowDerived } from './use-flow-derived';
import { useFlowDocument } from './use-flow-document';
import { clearDraft } from './use-flow-draft';
import { useFlowFieldReferences } from './use-flow-field-references';
import { useFlowLifecycle } from './use-flow-lifecycle';
import { useFlowOverlays } from './use-flow-overlays';
import { useFlowPersistence } from './use-flow-persistence';
import { useFlowSelection } from './use-flow-selection';
import { useFlowShortcuts } from './use-flow-shortcuts';
import { useFlowStructure } from './use-flow-structure';
import { useFlowVersions } from './use-flow-versions';

export interface MimicDesignerProps {
  definitionId?: null | string;
  disabled?: boolean;
}

export interface MimicDesignerEmit {
  (event: 'close'): void;
  (event: 'openVersion', id: string): void;
  (event: 'saved', payload: { id: null | string }): void;
}

type Translate = (key: string, args?: Record<string, unknown>) => string;

/**
 * 流程设计器组合根：只负责装配，不承载文档真源。
 * 结构编辑、定义加载、字段派生、持久化、剪贴板、浮层分别由对应 composable 承担，
 * 统一经 useFlowDocument.commit 修改文档并保留撤销/重做/脏标记。
 */
export function useMimicDesigner(
  props: MimicDesignerProps,
  emit: MimicDesignerEmit,
) {
  const {
    canRedo,
    canUndo,
    commit,
    dirty,
    document,
    lastSavedAt,
    load,
    markSaved,
    redo,
    snapshot,
    undo,
  } = useFlowDocument();
  const { selection, select } = useFlowSelection();

  const { t } = useI18n() as unknown as { t: Translate };
  const { hasAccessByCodes } = useAccess();

  function notify(message: string) {
    window.message.info(message);
  }

  const loadError = ref('');
  /**
   * 定义解析失败时必须整体禁用编辑/保存：此时 document 不是后端定义的真实内容，
   * 保存会把画布内容写成一条新定义（id 丢失），破坏原定义与表单绑定。
   */
  const disabled = computed(
    () => props.disabled || !document.value.canEdit || Boolean(loadError.value),
  );

  const canPublish = computed(() =>
    hasAccessByCodes(['workflow:definition:publish']),
  );
  const canCopy = computed(() =>
    hasAccessByCodes(['workflow:definition:copy']),
  );
  const canEditForm = computed(() => hasAccessByCodes(['workflow:form:edit']));
  const canPublishForm = computed(() =>
    hasAccessByCodes(['workflow:form:publish']),
  );
  const loadFailed = computed(() => Boolean(loadError.value));

  const ui = useFlowChrome();
  const definitionId = computed(() => props.definitionId);

  const definition = useFlowDefinition({
    baselineSet: (text) => {
      ui.formSchemaBaseline.value = text;
    },
    definitionId,
    disabled,
    document,
    load,
    loadError,
    notify,
    previewDocument: ui.previewDocument,
    previewOpen: ui.previewOpen,
    previewStepId: ui.previewStepId,
    previewStatusText: ui.previewStatusText,
    snapshot,
    t,
  });

  const lifecycle = useFlowLifecycle({
    activeDraftKey: definition.activeDraftKey,
    dirty,
    disabled,
    document,
    draftReady: definition.draftReady,
    notify,
    panelOpen: ui.panelOpen,
    previewOpen: ui.previewOpen,
    problemOpen: ui.problemOpen,
    snapshot,
    t,
  });

  const currentId = computed(() => props.definitionId ?? document.value.id);

  const derived = useFlowDerived({
    categoryList: definition.categoryList,
    commit,
    currentId,
    document,
    fieldCatalogError: lifecycle.fieldCatalogError,
    fieldDescriptors: lifecycle.fieldDescriptors,
    formPathList: definition.formPathList,
    previewDocument: ui.previewDocument,
    previewStepId: ui.previewStepId,
    selection,
    t,
  });

  const fieldReferences = useFlowFieldReferences({
    commit,
    disabled,
    document,
    fieldDescriptors: lifecycle.fieldDescriptors,
  });

  function locateStaleReference(reference: FieldReference) {
    overlays.locateTarget(reference);
  }

  /** 对照栏点击字段：高亮并定位到首个引用它的节点（WP4 验收项）。 */
  function locateFieldReference(field: string) {
    const stepId = fieldReferences.selectField(field);
    if (stepId) overlays.locateTarget({ stepId });
  }

  const persistence = useFlowPersistence({
    activeDraftKey: definition.activeDraftKey,
    activeTab: ui.activeTab,
    blockingWarning: derived.blockingWarning,
    blockingWarnings: derived.blockingWarnings,
    canEditForm,
    clearDraftKey: (key) => {
      clearDraft(key);
    },
    clearRestoredDraft: definition.clearRestoredDraft,
    currentId,
    desktopPanel: ui.desktopPanel,
    descriptorGuideOpen: ui.descriptorGuideOpen,
    disabled,
    document,
    emit,
    errorIssues: derived.errorIssues,
    fieldCatalogLoading: lifecycle.fieldCatalogLoading,
    formDesignTab: ui.formDesignTab,
    formSchemaBaseline: ui.formSchemaBaseline,
    isDesktop: ui.isDesktop,
    loading: definition.loading,
    markPersistedSnapshot: lifecycle.markPersistedSnapshot,
    markSaved,
    mobilePanel: ui.mobilePanel,
    notify,
    originalDef: definition.originalDef,
    panelOpen: ui.panelOpen,
    problemOpen: ui.problemOpen,
    releasePanel: ui.releasePanel,
    t,
  });

  const versions = useFlowVersions({
    currentId,
    diffBase: ui.diffBase,
    diffLabel: ui.diffLabel,
    diffTarget: ui.diffTarget,
    document,
    emit,
    notify,
    t,
    versionCompareOpen: ui.versionCompareOpen,
  });

  const structure = useFlowStructure({
    commit,
    disabled,
    document,
    notify,
    select,
    selection,
    t,
  });

  const clipboard = useFlowClipboard({
    commit,
    disabled,
    document,
    notify,
    select,
    selection,
    structure,
    t,
  });

  const overlays = useFlowOverlays({
    activeTab: ui.activeTab,
    commit,
    currentId,
    descriptorGuideOpen: ui.descriptorGuideOpen,
    dirty,
    disabled,
    document,
    errorIssues: derived.errorIssues,
    handlerPickerApi: ui.handlerPickerApi,
    isDesktop: ui.isDesktop,
    loading: definition.loading,
    nameMap: definition.nameMap,
    notify,
    panelOpen: ui.panelOpen,
    previewDocument: ui.previewDocument,
    previewOpen: ui.previewOpen,
    previewStepId: ui.previewStepId,
    previewStatusText: ui.previewStatusText,
    problemOpen: ui.problemOpen,
    refreshNameMap: () => definition.refreshNameMap(),
    save: () => persistence.handleSave(),
    select,
    selection,
    structure,
    t,
    warningIssues: derived.warningIssues,
  });

  const editorContext: FlowEditorContext = {
    addBranch: structure.addBranch,
    addDefaultBranch: structure.addDefaultBranch,
    closePanel: () => {
      ui.panelOpen.value = false;
    },
    commit,
    get disabled() {
      return disabled.value;
    },
    document,
    duplicate: structure.duplicate,
    errors: derived.errorsByStep,
    fieldDescriptors: lifecycle.fieldDescriptors,
    insert: structure.insert,
    issues: derived.issues,
    move: structure.move,
    moveBranch: structure.moveBranch,
    nameMap: definition.nameMap,
    notify,
    openHandlerPicker: overlays.openHandlerPicker,
    openPanel: () => {
      ui.panelOpen.value = true;
    },
    openPanelOnSelect: () => {
      // 桌面端右侧属性面板常驻；窄屏（<1280px）没有常驻面板，选中后必须弹出抽屉，
      // 否则已配置节点无法再次进入编辑（仅靠问题定位可达）。
      if (!ui.isDesktop.value) ui.panelOpen.value = true;
    },
    remove: structure.remove,
    removeCondition: structure.removeCondition,
    rename: structure.rename,
    renameCode: structure.renameCode,
    select,
    selection,
    updateApplicant: structure.updateApplicant,
    updateApproval: structure.updateApproval,
    updateBranch: structure.updateBranch,
  };

  useFlowShortcuts({
    copy: clipboard.copySelected,
    duplicate: clipboard.duplicateSelected,
    paste: clipboard.pasteClipboard,
    redo,
    remove: clipboard.removeSelected,
    save: () => {
      void persistence.handleSave();
    },
    undo,
  });

  function handlePublish() {
    void persistence.handlePublish(dirty.value);
  }

  const state = {
    ...definition,
    ...lifecycle,
    ...derived,
    ...fieldReferences,
    ...persistence,
    ...versions,
    ...structure,
    ...clipboard,
    ...overlays,
    ...ui,
    canCopy,
    canEditForm,
    canPublish,
    canPublishForm,
    canRedo,
    canUndo,
    close: () => emit('close'),
    dirty,
    disabled,
    document,
    editorContext,
    handlePublish,
    lastSavedAt,
    locateFieldReference,
    locateStaleReference,
    loadFailed,
    redo,
    selection,
    undo,
  };
  return state;
}

export type MimicDesignerState = ReturnType<typeof useMimicDesigner>;
