import type { HandlerAuthVo } from '@/api/workflow/designer/model';
import type {
  FlowDocument,
  FlowIssue,
  FlowIssueAnchor,
  Selection,
} from '@mud/workflow/core';

import type { ComputedRef, Ref } from 'vue';

import type { FlowStructure } from './use-flow-structure';

import { nextTick, ref } from 'vue';

import { clearStaleBusinessDescriptor } from '@mud/workflow/core';
import { Modal } from 'antdv-next';

import {
  findApprovalStep,
  findBranchParent,
  findStep,
} from './use-flow-editor';

type DesignerTab = 'basic' | 'flow' | 'form' | 'release';

/** 可定位目标的最小形状：issue 与 FieldReference 均可直接传入 */
export interface LocatableTarget {
  anchor?: FlowIssueAnchor;
  branchId?: string;
  stepId?: string;
}

interface HandlerPickerApi {
  open: () => void;
  setData: (data: {
    selected: { handlerName: string; storageId: string }[];
    tab?: string;
  }) => void;
}

export interface FlowOverlaysDeps {
  activeTab: Ref<DesignerTab>;
  commit: (
    mutator: (draft: FlowDocument) => void,
    options?: { historyKey?: string },
  ) => void;
  currentId: ComputedRef<null | string | undefined>;
  descriptorGuideOpen: Ref<boolean>;
  dirty: ComputedRef<boolean>;
  disabled: ComputedRef<boolean>;
  document: Ref<FlowDocument>;
  errorIssues: ComputedRef<FlowIssue[]>;
  handlerPickerApi: HandlerPickerApi;
  isDesktop: Ref<boolean>;
  loading: Ref<boolean>;
  nameMap: Ref<Record<string, string>>;
  notify: (message: string) => void;
  panelOpen: Ref<boolean>;
  previewDocument: Ref<FlowDocument | null>;
  previewOpen: Ref<boolean>;
  previewStepId: Ref<null | string>;
  previewStatusText: Ref<string>;
  problemOpen: Ref<boolean>;
  refreshNameMap: () => Promise<void>;
  save: () => Promise<boolean>;
  select: (selection: Selection) => void;
  selection: Ref<Selection>;
  structure: Pick<FlowStructure, 'updateApproval'>;
  t: (key: string, args?: Record<string, unknown>) => string;
  warningIssues: ComputedRef<FlowIssue[]>;
}

export function useFlowOverlays(deps: FlowOverlaysDeps) {
  const {
    activeTab,
    commit,
    currentId,
    descriptorGuideOpen,
    dirty,
    disabled,
    document,
    errorIssues,
    handlerPickerApi,
    isDesktop,
    loading,
    nameMap,
    notify,
    panelOpen,
    previewDocument,
    previewOpen,
    previewStepId,
    previewStatusText,
    problemOpen,
    refreshNameMap,
    save,
    select,
    structure,
    t,
    warningIssues,
  } = deps;

  const simulateOpen = ref(false);
  const pickerNodeId = ref('');

  function scrollToStep(id: string) {
    if (!id) return;
    void nextTick(() => {
      window.document
        .querySelector(`[data-step-id="${id}"]`)
        ?.scrollIntoView({ block: 'center', behavior: 'smooth' });
    });
  }

  function selectionAnchorId(target: Selection): string {
    if (target.type === 'step' || target.type === 'branch') return target.id;
    if (target.type === 'condition') {
      const row = findBranchParent(document.value.steps, target.branchId);
      return row?.host.id ?? '';
    }
    return '';
  }

  function handleOutlineSelect(target: Selection) {
    select(target);
    scrollToStep(selectionAnchorId(target));
  }

  function openDescriptorGuide() {
    descriptorGuideOpen.value = false;
    activeTab.value = 'form';
  }

  /** 引导卡「改用在线表单」：切到 ONLINE（未选表单），残留描述符一并清理 */
  function switchToOnlineForm() {
    commit(
      (draft) => {
        draft.formBinding = { kind: 'ONLINE', formId: '', formVersionId: '' };
        draft.formDesign = undefined;
        clearStaleBusinessDescriptor(draft);
      },
      { historyKey: 'flow.formBinding.switchOnline' },
    );
    descriptorGuideOpen.value = false;
  }

  /** 引导卡「改为无表单」：二次确认后清空绑定与描述符 */
  function confirmSwitchToNoForm() {
    Modal.confirm({
      title: t('pages.workflow.mimic.designer.switchNoneConfirm.title'),
      content: t('pages.workflow.mimic.designer.switchNoneConfirm.content'),
      okText: t('pages.workflow.mimic.designer.switchNone'),
      cancelText: t('pages.common.cancel'),
      onOk: () => {
        commit(
          (draft) => {
            draft.formBinding = null;
            clearStaleBusinessDescriptor(draft);
          },
          { historyKey: 'flow.formBinding.switchNone' },
        );
        descriptorGuideOpen.value = false;
      },
    });
  }

  /** 定位目标最小形状：issue 与 FieldReference 都可直接传入 */
  function locateTarget(target: LocatableTarget) {
    if (target.anchor === 'basic') {
      activeTab.value = 'basic';
      problemOpen.value = false;
      return;
    }
    if (target.anchor === 'form') {
      activeTab.value = 'form';
      problemOpen.value = false;
      return;
    }
    if (target.anchor === 'release') {
      activeTab.value = 'release';
      problemOpen.value = false;
      return;
    }
    if (target.branchId) {
      const row = findBranchParent(document.value.steps, target.branchId);
      if (row) {
        select({
          type: 'condition',
          branchId: target.branchId,
          branchIndex: row.index,
        });
      }
    } else if (target.stepId) {
      const step = findStep(document.value.steps, target.stepId);
      select(
        step?.kind === 'branch'
          ? { type: 'branch', id: target.stepId }
          : { type: 'step', id: target.stepId },
      );
    } else {
      select({ type: 'flow' });
    }
    problemOpen.value = false;
    if (!isDesktop.value && target.stepId) panelOpen.value = true;
    scrollToStep(target.stepId ?? '');
  }

  function handleLocate(issue: FlowIssue) {
    locateTarget(issue);
  }

  function problemsRevalidate() {
    notify(
      t('pages.workflow.mimic.designer.revalidated', {
        errors: errorIssues.value.length,
        warnings: warningIssues.value.length,
      }),
    );
  }

  function handlePanelDone() {
    if (isDesktop.value) {
      notify(t('pages.workflow.mimic.designer.autoSaved'));
      return;
    }
    panelOpen.value = false;
  }

  function openHandlerPicker(nodeId: string, tab?: string) {
    const step = findApprovalStep(document.value.steps, nodeId);
    if (!step || disabled.value) return;
    pickerNodeId.value = nodeId;
    handlerPickerApi.setData({
      selected: step.permissionFlag.filter(Boolean).map((flag) => ({
        handlerName: nameMap.value[flag] ?? flag,
        storageId: flag,
      })),
      tab,
    });
    handlerPickerApi.open();
  }

  function handlePickerFinish(rows: HandlerAuthVo[]) {
    const values = [
      ...new Set(
        rows
          .map((row) => row.storageId)
          .filter((value): value is string => Boolean(value)),
      ),
    ];
    structure.updateApproval(pickerNodeId.value, { permissionFlag: values });
    void refreshNameMap();
  }

  async function handleSimulate() {
    if (disabled.value || loading.value) return;
    if (currentId.value && !dirty.value) {
      simulateOpen.value = true;
      return;
    }
    Modal.confirm({
      title: t('pages.workflow.mimic.designer.simulateTitle'),
      content: t('pages.workflow.mimic.designer.simulateContent'),
      okText: t('pages.workflow.mimic.designer.saveAndSimulate'),
      cancelText: t('pages.common.cancel'),
      onOk: async () => {
        if (await save()) simulateOpen.value = true;
      },
    });
  }

  async function openPreview() {
    previewDocument.value = null;
    previewStepId.value = null;
    previewStatusText.value = '';
    await refreshNameMap();
    previewOpen.value = true;
  }

  return {
    confirmSwitchToNoForm,
    handleLocate,
    handleOutlineSelect,
    locateTarget,
    handlePanelDone,
    handlePickerFinish,
    handleSimulate,
    openDescriptorGuide,
    openHandlerPicker,
    openPreview,
    problemsRevalidate,
    simulateOpen,
    switchToOnlineForm,
  };
}
