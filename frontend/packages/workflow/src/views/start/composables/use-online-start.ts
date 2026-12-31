import type {
  StartableDefinition,
  WorkflowDirectoryUser,
  WorkflowExecutionForm,
  WorkflowOnlineStartResult,
} from '../../../core/index.js';
import type { WorkflowViewContext } from '../../api.js';
import type { WorkflowAttachmentFile } from '../../task/WorkflowAttachmentCopy.vue';

import { computed, ref, watch } from 'vue';

import { message } from 'antdv-next';

import {
  createStartAttemptId,
  createStartIdempotencyKey,
  normalizeFieldPermissions,
  recordWorkflowStartUsage,
} from '../../../core/index.js';
import { useAsyncGuard } from '../../composables/async-guard.js';
import {
  removeStartDraft,
  startDraftKey,
  useStartDraft,
} from './use-start-draft.js';
import {
  classifyStartFailure,
  expectedRevisionOf,
  fieldPermissionsOf,
  formVersionIdOf,
  startFailureMessage,
} from './use-start-submit.js';

export interface OnlineStartRenderer {
  getData: () => Record<string, unknown>;
  reset: () => void;
  validate: () => boolean | Promise<boolean>;
  waitForUploads: () => Promise<void> | void;
}

export interface OnlineStartAttachments {
  fileId: () => string | undefined;
  flowCopyList: () => undefined | { userId: string; userName?: string }[];
}

export interface UseOnlineStartOptions {
  attachments: () => null | OnlineStartAttachments | undefined;
  context: WorkflowViewContext;
  definitionId: () => string;
  onCancel: () => void;
  renderer: () => null | OnlineStartRenderer | undefined;
  storageNamespace?: string;
  title?: () => string | undefined;
}

/** 在线表单发起页状态与动作：加载详情、草稿恢复/自动保存、提交与幂等重试。 */
export function useOnlineStart(options: UseOnlineStartOptions) {
  const context = options.context;
  const storageNamespace =
    options.storageNamespace?.trim() || context.namespace?.trim() || 'workflow';

  const loading = ref(false);
  const loadError = ref('');
  const definition = ref<null | StartableDefinition>(null);
  const form = ref<null | WorkflowExecutionForm>(null);

  const businessTitle = ref('');
  const initialData = ref<Record<string, unknown>>({});
  const submitting = ref(false);
  const submitError = ref('');
  const restoredFromDraft = ref(false);
  const previewOpen = ref(false);
  const success = ref<WorkflowOnlineStartResult>();
  const copyUsers = ref<WorkflowDirectoryUser[]>([]);
  const files = ref<WorkflowAttachmentFile[]>([]);

  const loadGuard = useAsyncGuard();
  const submitGuard = useAsyncGuard();

  let startAttemptId = createStartAttemptId();
  let submitFailed = false;

  const headingText = computed(
    () => options.title?.() || definition.value?.flowName || '发起流程',
  );
  const formVo = computed(() => form.value?.form);
  const formVersionId = computed(() => formVersionIdOf(form.value));
  const revision = computed(() => expectedRevisionOf(form.value));
  const fieldPermissions = computed(() =>
    normalizeFieldPermissions(
      fieldPermissionsOf(form.value) ?? definition.value?.fieldPermissions,
    ),
  );
  const canViewTaskList = computed(() => Boolean(context.openTaskList));
  const actionsVisible = computed(
    () =>
      Boolean(formVo.value) &&
      !success.value &&
      !loading.value &&
      !loadError.value,
  );

  function defaultTitle(item: StartableDefinition) {
    return `${item.flowName ?? '流程'} - ${new Date().toLocaleDateString()}`;
  }

  function draftKey() {
    return definition.value
      ? startDraftKey(storageNamespace, definition.value)
      : '';
  }

  const {
    continueDraft,
    discardDraft,
    draft,
    draftMode,
    draftOpen,
    draftStale,
    inspectDraft,
    markDirty: markDraftDirty,
    resetDraftState,
    saveDraft,
    saveDraftNow,
  } = useStartDraft({
    applyDraft: (stored) => {
      restoredFromDraft.value = true;
      businessTitle.value = stored.title || businessTitle.value;
      initialData.value = { ...stored.formData };
    },
    definition: () => definition.value,
    formData: () => options.renderer()?.getData() ?? {},
    formVersionId: () => formVersionId.value,
    hasSuccess: () => Boolean(success.value),
    onNoDraft: () => resetState(),
    storageNamespace: () => storageNamespace,
    title: () => businessTitle.value,
  });

  function resetState() {
    submitGuard.next();
    submitting.value = false;
    businessTitle.value = definition.value
      ? defaultTitle(definition.value)
      : '';
    initialData.value = {};
    restoredFromDraft.value = false;
    submitError.value = '';
    success.value = undefined;
    copyUsers.value = [];
    files.value = [];
    resetDraftState();
    startAttemptId = createStartAttemptId();
    submitFailed = false;
  }

  function markDirty() {
    markDraftDirty();
    if (submitFailed) {
      submitFailed = false;
      startAttemptId = createStartAttemptId();
    }
  }

  function restartDraft() {
    discardDraft();
    resetState();
    options.renderer()?.reset();
  }

  async function submit() {
    const item = definition.value;
    // 上传等待与表单校验期间同样置忙：确认按钮连点会发出第二次发起
    if (!item || !formVo.value || submitting.value) return;
    submitting.value = true;
    const current = submitGuard.next();
    try {
      submitError.value = '';
      if (!businessTitle.value.trim()) {
        message.warning('请输入流程标题');
        return;
      }
      if (!revision.value) {
        submitError.value = '流程信息已过期，请刷新页面后重新发起';
        return;
      }
      const renderer = options.renderer();
      await renderer?.waitForUploads();
      if (!submitGuard.isCurrent(current)) return;
      if (!(await renderer?.validate())) {
        message.warning('请完善表单必填项');
        return;
      }
      if (!submitGuard.isCurrent(current)) return;
      const attachments = options.attachments();
      const result = await context.api.start.startOnline(
        {
          definitionId: String(item.definitionId),
          expectedRevision: revision.value,
          businessTitle: businessTitle.value.trim(),
          formData: renderer?.getData() ?? {},
          ...(attachments?.fileId() ? { fileId: attachments.fileId() } : {}),
          ...(attachments?.flowCopyList()
            ? { flowCopyList: attachments.flowCopyList() }
            : {}),
        },
        {
          idempotencyKey: createStartIdempotencyKey(
            String(item.definitionId),
            startAttemptId,
          ),
        },
      );
      if (!submitGuard.isCurrent(current)) return;
      startAttemptId = createStartAttemptId();
      submitFailed = false;
      success.value = result;
      removeStartDraft(draftKey());
      resetDraftState();
      recordWorkflowStartUsage(storageNamespace, String(item.definitionId));
    } catch (error) {
      if (!submitGuard.isCurrent(current)) return;
      submitFailed = true;
      const kind = classifyStartFailure(error);
      submitError.value = startFailureMessage(error, kind);
    } finally {
      if (submitGuard.isCurrent(current)) submitting.value = false;
    }
  }

  function restart() {
    resetState();
    options.renderer()?.reset();
  }

  function cancel() {
    saveDraft();
    options.onCancel();
  }

  async function load() {
    const current = loadGuard.next();
    resetState();
    definition.value = null;
    businessTitle.value = '';
    initialData.value = {};
    loading.value = true;
    loadError.value = '';
    form.value = null;
    try {
      const items = await context.api.start.list();
      if (!loadGuard.isCurrent(current)) return;
      const definitionId = options.definitionId();
      const item = items.find(
        (candidate: StartableDefinition) =>
          String(candidate.definitionId) === definitionId,
      );
      if (!item) {
        loadError.value = '未找到该可发起流程，可能已下线或无权发起';
        return;
      }
      definition.value = item;
      businessTitle.value = defaultTitle(item);
      const detail = await context.api.start.loadOnlineForm(definitionId);
      if (!loadGuard.isCurrent(current)) return;
      if (!detail?.form) {
        loadError.value = '该流程未绑定可发起的在线表单';
        return;
      }
      form.value = detail;

      inspectDraft();
    } catch (error) {
      if (!loadGuard.isCurrent(current)) return;
      if (classifyStartFailure(error) === 'access') {
        loadError.value = '该流程的发起权限已变更，无法继续发起';
        return;
      }
      loadError.value =
        error instanceof Error ? error.message : '在线表单加载失败';
    } finally {
      if (loadGuard.isCurrent(current)) loading.value = false;
    }
  }

  watch(
    () => options.definitionId(),
    (id) => {
      if (id) {
        void load();
        return;
      }
      loadGuard.next();
      resetState();
      definition.value = null;
      form.value = null;
      businessTitle.value = '';
      initialData.value = {};
      loading.value = false;
      loadError.value = '缺少流程定义标识，无法加载发起表单';
    },
    { immediate: true },
  );

  return {
    actionsVisible,
    businessTitle,
    cancel,
    canViewTaskList,
    continueDraft,
    copyUsers,
    definition,
    draft,
    draftMode,
    draftOpen,
    draftStale,
    fieldPermissions,
    files,
    formVo,
    headingText,
    initialData,
    loadError,
    loading,
    markDirty,
    previewOpen,
    restart,
    restartDraft,
    restoredFromDraft,
    saveDraftNow,
    submit,
    submitError,
    submitting,
    success,
  };
}
