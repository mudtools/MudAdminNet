import type {
  DefJson,
  DesignerSaveBo,
  DesignerSaveFormBo,
  DesignerSaveVo,
} from '@/api/workflow/designer/model';
import type { WorkflowBusinessFormDescriptor } from '@mud/contracts/workflow';
import type { FlowDocument, FlowIssue } from '@mud/workflow/core';

import type { ComputedRef, Ref } from 'vue';

import { computed, nextTick, ref, watch } from 'vue';

import { saveDesignerJson } from '@/api/workflow/designer';
import {
  emptyFormRule,
  mergeNodeEvents,
  serializeDocument,
  stringifyFormRule,
  toBusinessFormDescriptorInput,
} from '@mud/workflow/core';

import { flowFormDocumentErrors } from './flow-form-document-errors';
import { currentFormSchemaText } from './flow-form-schema-text';

export function businessFormDescriptor(
  document: FlowDocument,
): undefined | WorkflowBusinessFormDescriptor {
  const value = document.startExt?.BusinessFormDescriptor;
  if (!value) return undefined;
  try {
    return (
      typeof value === 'string' ? JSON.parse(value) : value
    ) as WorkflowBusinessFormDescriptor;
  } catch {
    return undefined;
  }
}

type DesignerTab = 'basic' | 'flow' | 'form' | 'release';

type PanelInstance = null | { validate?: () => Promise<boolean> };

export interface FlowPersistenceDeps {
  activeDraftKey: Ref<string>;
  activeTab: Ref<DesignerTab>;
  canEditForm: ComputedRef<boolean>;
  clearDraftKey: (key: string) => void;
  clearRestoredDraft: () => void;
  currentId: ComputedRef<null | string | undefined>;
  desktopPanel: Ref<PanelInstance>;
  descriptorGuideOpen: Ref<boolean>;
  disabled: ComputedRef<boolean>;
  document: Ref<FlowDocument>;
  emit: {
    (event: 'openVersion', id: string): void;
    (event: 'saved', payload: { id: null | string }): void;
  };
  fieldCatalogLoading: Ref<boolean>;
  formDesignTab: Ref<null | {
    flush?: () => string[];
    validate: () => string[];
  }>;
  formSchemaBaseline: Ref<string>;
  isDesktop: Ref<boolean>;
  loading: Ref<boolean>;
  markPersistedSnapshot: () => void;
  markSaved: () => void;
  mobilePanel: Ref<PanelInstance>;
  notify: (message: string) => void;
  originalDef: Ref<DefJson | null>;
  panelOpen: Ref<boolean>;
  problemOpen: Ref<boolean>;
  releasePanel: Ref<null | { autoValidate: () => void }>;
  t: (key: string, args?: Record<string, unknown>) => string;
  errorIssues: ComputedRef<FlowIssue[]>;
  blockingWarning: ComputedRef<FlowIssue | undefined>;
  blockingWarnings: ComputedRef<FlowIssue[]>;
}

export function useFlowPersistence(deps: FlowPersistenceDeps) {
  const {
    activeDraftKey,
    activeTab,
    canEditForm,
    clearDraftKey,
    clearRestoredDraft,
    currentId,
    desktopPanel,
    descriptorGuideOpen,
    disabled,
    document,
    emit,
    fieldCatalogLoading,
    formDesignTab,
    formSchemaBaseline,
    isDesktop,
    loading,
    markPersistedSnapshot,
    markSaved,
    mobilePanel,
    notify,
    originalDef,
    panelOpen,
    problemOpen,
    releasePanel,
    t,
    errorIssues,
    blockingWarning,
    blockingWarnings,
  } = deps;

  const saving = ref(false);
  const saveError = ref('');

  // 保存失败后用户一旦继续编辑/撤销，旧错误横幅即失效：
  // 否则「失败原因」会长期挂在顶栏，与当前文档状态不符（P5）。
  watch(
    document,
    () => {
      if (saveError.value) saveError.value = '';
    },
    { deep: true },
  );

  function buildFormPayload(): DesignerSaveFormBo {
    const binding = document.value.formBinding;
    if (!binding || binding.kind === 'NONE') return { mode: 'none' };
    if (binding.kind === 'BUSINESS') {
      // 保存载荷使用编辑态输入（无 route），route 由后端按绑定注入。
      const descriptor = businessFormDescriptor(document.value);
      return {
        mode: 'business',
        route: binding.route,
        descriptor: descriptor
          ? toBusinessFormDescriptorInput(descriptor)
          : undefined,
      };
    }
    const design = document.value.formDesign;
    if (!binding.formId) {
      // 新建在线表单：流程保存是唯一创建入口，必须携带结构。
      return {
        mode: 'online',
        schema:
          currentFormSchemaText(document.value) ||
          stringifyFormRule(emptyFormRule()),
        formCode: design?.formCode,
        formName: design?.formName,
        categoryId: design?.categoryId,
      };
    }
    // 已绑定在线表单：版本真源唯一在表单库，这里只记录精确引用（WP2）。
    return {
      mode: 'online',
      formId: binding.formId,
      formVersionId: binding.formVersionId || undefined,
      expectedFormContentHash: design?.formContentHash || undefined,
    };
  }

  /**
   * 保存/预检载荷的唯一构建口径（handleSave、applySaveResult、发布页签共用）。
   * 编辑态的表单绑定可能不完整（刚切到在线表单、只选了表单未带出精确版本），
   * 此时 serializeDocument 会抛 FlowParseError；渲染期调用方必须容错，不得把异常抛进 render。
   */
  function buildDesignerPayload(): DesignerSaveBo {
    return {
      expectedRevision: document.value.designRevision,
      definition: mergeNodeEvents(
        originalDef.value,
        serializeDocument(document.value),
      ),
      form: buildFormPayload(),
    };
  }

  /**
   * 渲染期安全的 payload：序列化失败时降级为 null 并携带原因，
   * 避免「发布设置」页签常驻求值把异常抛进渲染函数导致整个设计器 body 中断。
   */
  const designerPayloadState = computed<{
    error: string;
    payload: DesignerSaveBo | null;
  }>(() => {
    try {
      return { error: '', payload: buildDesignerPayload() };
    } catch (error) {
      return {
        error: error instanceof Error ? error.message : String(error),
        payload: null,
      };
    }
  });
  const designerPayload = computed(() => designerPayloadState.value.payload);
  const payloadError = computed(() => designerPayloadState.value.error);

  function applySaveResult(result: DesignerSaveVo) {
    const schema = currentFormSchemaText(document.value);
    document.value.id = result.definitionId;
    document.value.designRevision = result.revision;
    document.value.formBinding = result.formBinding;
    if (result.formBinding?.kind === 'ONLINE') {
      document.value.formDesign = {
        version: document.value.formDesign?.version ?? 0,
        status: document.value.formDesign?.status ?? 0,
        formId: result.formBinding.formId,
        formVersionId: result.formVersionId ?? result.formBinding.formVersionId,
        schema: schema || document.value.formDesign?.schema,
        formContentHash: result.formContentHash,
      };
    } else {
      document.value.formDesign = undefined;
    }
    formSchemaBaseline.value = schema;
    // 保存成功后定义必然可序列化；兜底重算防止任何边界时序拿到 null。
    const savedDefinition =
      designerPayloadState.value.payload?.definition ??
      mergeNodeEvents(originalDef.value, serializeDocument(document.value));
    originalDef.value = {
      ...savedDefinition,
      id: result.definitionId,
      designRevision: result.revision,
      formBinding: result.formBinding,
      formDesign: document.value.formDesign,
    };
    markSaved();
  }

  async function handleSave(): Promise<boolean> {
    if (disabled.value || loading.value || saving.value) return false;
    if (fieldCatalogLoading.value) {
      notify(t('pages.workflow.mimic.designer.fieldCatalogLoadingSave'));
      return false;
    }
    // 编辑态先落文档再构建载荷：业务描述符等输入若未提交，
    // 保存会用旧快照，用户看到「保存成功」但配置丢失（P4）。
    const flushErrors = formDesignTab.value?.flush?.() ?? [];
    const firstFlushError = flushErrors[0];
    if (firstFlushError) {
      notify(firstFlushError);
      activeTab.value = 'form';
      return false;
    }
    // 表单页签按需挂载，未打开时用文档级校验兜底（WP7）。
    const formErrors =
      formDesignTab.value?.validate() ??
      flowFormDocumentErrors(document.value, t);
    const firstFormError = formErrors[0];
    if (firstFormError) {
      notify(firstFormError);
      activeTab.value = 'form';
      return false;
    }
    const panel =
      isDesktop.value && activeTab.value === 'flow'
        ? desktopPanel.value
        : panelOpen.value
          ? mobilePanel.value
          : null;
    if (panel?.validate && !(await panel.validate())) {
      notify(t('pages.workflow.mimic.designer.fixPanelIssues'));
      return false;
    }
    if (errorIssues.value.length > 0) {
      problemOpen.value = true;
      notify(
        t('pages.workflow.mimic.designer.unfixedIssues', {
          count: errorIssues.value.length,
        }),
      );
      return false;
    }
    // blocking warning：不硬报错误，弹三动作引导（去配置/改用在线/改为无表单）
    if (blockingWarning.value) {
      descriptorGuideOpen.value = true;
      return false;
    }
    const payload = buildFormPayload();
    if (payload.schema && !canEditForm.value) {
      notify(t('pages.workflow.mimic.designer.noFormEditPermission'));
      return false;
    }
    saving.value = true;
    saveError.value = '';
    try {
      const result = await saveDesignerJson(buildDesignerPayload());
      applySaveResult(result);
      // 记录保存后的文档快照，抑制 revision 回写触发的草稿重写（否则会误报未保存修改）
      markPersistedSnapshot();
      if (activeDraftKey.value) clearDraftKey(activeDraftKey.value);
      clearRestoredDraft();
      emit('saved', { id: currentId.value ?? null });
      notify(
        t('pages.workflow.mimic.designer.saveSuccess', {
          revision: result.revision,
        }),
      );
      return true;
    } catch (error) {
      saveError.value =
        error instanceof Error
          ? error.message
          : t('pages.workflow.mimic.designer.saveFailed');
      return false;
    } finally {
      saving.value = false;
    }
  }

  async function handlePublish(dirty: boolean) {
    if (disabled.value || !currentId.value) return;
    if (fieldCatalogLoading.value) {
      notify(t('pages.workflow.mimic.designer.fieldCatalogLoadingPublish'));
      return;
    }
    if (dirty) {
      const ok = await handleSave();
      if (!ok) return;
    }
    // 发布阻断级 warning（缺默认分支等）：保存草稿可以，发布会被后端门禁拒绝，
    // 这里前置拦截并打开问题抽屉，避免用户填完发布设置才被拒。
    if (blockingWarnings.value.length > 0) {
      problemOpen.value = true;
      notify(
        t('pages.workflow.mimic.designer.publishBlockedWarnings', {
          count: blockingWarnings.value.length,
        }),
      );
      return;
    }
    activeTab.value = 'release';
    // 进入发布设置后若未预检/预检过期，自动补一次预检，避免静默禁用。
    await nextTick();
    releasePanel.value?.autoValidate();
  }

  return {
    buildDesignerPayload,
    buildFormPayload,
    designerPayload,
    handlePublish,
    handleSave,
    payloadError,
    saveError,
    saving,
  };
}

export type FlowPersistence = ReturnType<typeof useFlowPersistence>;
