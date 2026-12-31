import type {
  MobileTaskAction,
  MobileTaskActionResult,
  MobileTaskDetail,
  TaskActionType,
} from '@/types/mobile';

import { computed, onMounted, ref, watch } from 'vue';

import { showToast } from '@/adapters/mobile-ui';
import { $t as t } from '@/locales';
import { createBrowserStorage } from '@/runtime';
import {
  errorMessage,
  isOfflineError,
  isTimeoutError,
  TaskStaleError,
} from '@/utils/errors';
import {
  clearTaskIdempotencyIntentInBrowser,
  resolveTaskIdempotencyKeyInBrowser,
} from '@/utils/idempotency';
import { useNetwork, useProjection, useRuntime } from '@/utils/inject';
import {
  getWorkflowTaskErrorCode,
  WORKFLOW_TASK_ALREADY_PROCESSED,
} from '@mud/workflow/core';

export const ACTION_ORDER: TaskActionType[] = [
  'claim',
  'approve',
  'reject',
  'transfer',
  'addSignature',
  'reductionSignature',
];
export const ACTION_TONES = {
  addSignature: 'primary',
  approve: 'primary',
  claim: 'primary',
  reductionSignature: 'primary',
  reject: 'danger',
  transfer: 'warning',
} as const;
export const SOLID_ACTIONS = new Set<TaskActionType>(['approve', 'claim']);

export interface TaskActionCallbacks {
  onClaimed: (result: MobileTaskActionResult) => void;
  onStale: () => void;
  onSuccess: (result: MobileTaskActionResult) => void;
}

/** 任务办理状态机：动作排序、意见草稿、目标选择、幂等键与错误分流。 */
export function useTaskActions(
  props: { task: MobileTaskDetail },
  callbacks: TaskActionCallbacks,
) {
  const projection = useProjection();
  const network = useNetwork();
  const runtime = useRuntime();
  const processing = ref(false);
  const submittingType = ref<null | TaskActionType>(null);
  const error = ref('');
  const opinion = ref('');
  const pendingAction = ref<null | TaskActionType>(null);
  const selectedTargets = ref<string[]>([]);

  // 服务端 actions 只收录可用动作，前端只负责按固定顺序排布与选择目标。
  const allowed = computed(
    () => new Set(props.task.actions.map((action) => action.type)),
  );
  const orderedActions = computed(() =>
    ACTION_ORDER.map((type) =>
      props.task.actions.find((action) => action.type === type),
    ).filter((action): action is MobileTaskAction => Boolean(action)),
  );
  // 认领不携带办理意见，只剩认领动作时不必让用户填一个不会被提交的意见框
  const needsOpinion = computed(() =>
    orderedActions.value.some((action) => action.type !== 'claim'),
  );

  /** 目标字段由服务端 requiredFields 决定：userId 单选，userIds 多选。 */
  function targetFieldOf(action: MobileTaskAction | undefined) {
    if (!action?.targets) return null;
    return action.requiredFields?.includes('userIds') ? 'userIds' : 'userId';
  }

  const pending = computed(() =>
    props.task.actions.find((action) => action.type === pendingAction.value),
  );
  const pendingTargets = computed(() => pending.value?.targets ?? []);
  const pendingMulti = computed(
    () => targetFieldOf(pending.value) === 'userIds',
  );
  const sheetOpen = computed({
    get: () => pendingAction.value !== null,
    set: (open: boolean) => {
      if (open) return;
      pendingAction.value = null;
      error.value = '';
    },
  });
  const sheetTitleId = computed(
    () => `${pendingAction.value ?? 'transfer'}-title`,
  );

  // 意见草稿按任务持久化：离线或切走页面后回来仍能继续填写，不依赖组件是否被缓存。
  const draftStorage = createBrowserStorage(runtime.session.namespace);
  const draftKey = computed(() => `task-draft:${props.task.id}`);

  function readDraft() {
    try {
      return draftStorage.getItem(draftKey.value) ?? '';
    } catch {
      return '';
    }
  }

  function writeDraft(value: string) {
    try {
      if (value.trim()) draftStorage.setItem(draftKey.value, value);
      else draftStorage.removeItem(draftKey.value);
    } catch {
      // 存储不可用时仅保留当前页面内的草稿。
    }
  }

  onMounted(() => {
    opinion.value = readDraft();
  });

  watch(
    () => props.task.id,
    () => {
      opinion.value = readDraft();
      pendingAction.value = null;
      selectedTargets.value = [];
      error.value = '';
    },
  );

  watch(opinion, (value) => writeDraft(value));

  function toggleTarget(userId: string) {
    if (!pendingMulti.value) {
      selectedTargets.value = [userId];
      return;
    }
    selectedTargets.value = selectedTargets.value.includes(userId)
      ? selectedTargets.value.filter((item) => item !== userId)
      : [...selectedTargets.value, userId];
  }

  function fingerprint(type: TaskActionType, targets: string[]) {
    return JSON.stringify([
      props.task.id,
      props.task.version,
      type,
      opinion.value,
      targets,
    ]);
  }

  function trigger(type: TaskActionType) {
    const action = props.task.actions.find((item) => item.type === type);
    if (targetFieldOf(action)) {
      selectedTargets.value = [];
      error.value = '';
      pendingAction.value = type;
      return;
    }
    void submit(type);
  }

  function run(
    type: TaskActionType,
    targets: string[],
    idempotencyKey: string,
  ) {
    const base = {
      expectedVersion: props.task.version,
      idempotencyKey,
      taskId: props.task.id,
    };
    if (type === 'claim') {
      return projection.claim(base);
    }
    if (type === 'transfer') {
      const [targetUserId = ''] = targets;
      return projection.transfer({
        ...base,
        message: opinion.value,
        targetUserId,
      });
    }
    if (type === 'addSignature' || type === 'reductionSignature') {
      return projection.signature({
        ...base,
        message: opinion.value,
        operation: type,
        targetUserIds: targets,
      });
    }
    return projection.complete({
      ...base,
      action: type,
      formCustom: props.task.formCustom,
      formPath: props.task.formPath,
      message: opinion.value,
    });
  }

  function isWriteRetrySafe(reason: unknown) {
    return !network.online || isOfflineError(reason) || isTimeoutError(reason);
  }

  async function submit(type: TaskActionType) {
    if (processing.value) return;
    if (
      !allowed.value.has(type) ||
      props.task.readOnly ||
      props.task.invalidReason
    ) {
      showToast(t('pages.app.tasks.actionPanel.notAllowed'));
      return;
    }
    if (type === 'reject' && !opinion.value.trim()) {
      showToast(t('pages.app.tasks.actionPanel.rejectOpinionRequired'));
      return;
    }
    const field = targetFieldOf(
      props.task.actions.find((action) => action.type === type),
    );
    const targets = field ? [...selectedTargets.value].sort() : [];
    if (field && !targets.length) {
      showToast(
        field === 'userIds'
          ? t('pages.app.tasks.actionPanel.targetUserRequired')
          : t('pages.app.tasks.actionPanel.transferUserRequired'),
      );
      return;
    }
    const idempotencyKey = resolveTaskIdempotencyKeyInBrowser(
      runtime.session.namespace,
      props.task.id,
      type,
      fingerprint(type, targets),
    );
    if (!network.online) {
      error.value = t('pages.app.tasks.actionPanel.offlineHandling');
      return;
    }
    processing.value = true;
    submittingType.value = type;
    error.value = '';
    try {
      const result = await run(type, targets, idempotencyKey);
      clearTaskIdempotencyIntentInBrowser(
        runtime.session.namespace,
        props.task.id,
      );
      // 成功后清空意见与草稿，避免同一任务重载后旧意见被再次带入提交
      opinion.value = '';
      writeDraft('');
      pendingAction.value = null;
      selectedTargets.value = [];
      // 认领后任务仍在待办里且办理人变了，详情必须重载才能拿到同意/驳回等动作。
      if (type === 'claim') callbacks.onClaimed(result);
      else callbacks.onSuccess(result);
    } catch (reason) {
      if (reason instanceof TaskStaleError) {
        clearTaskIdempotencyIntentInBrowser(
          runtime.session.namespace,
          props.task.id,
        );
        showToast(reason.message);
        callbacks.onStale();
      } else if (
        getWorkflowTaskErrorCode(reason) === WORKFLOW_TASK_ALREADY_PROCESSED
      ) {
        // 幂等键指纹含 version，任务已被他人办理时版本不变，保留键只会永久复用同一结果。
        clearTaskIdempotencyIntentInBrowser(
          runtime.session.namespace,
          props.task.id,
        );
        showToast(t('pages.app.tasks.actionPanel.alreadyHandled'));
        callbacks.onStale();
      } else {
        error.value = `${errorMessage(reason)}${isWriteRetrySafe(reason) ? t('pages.app.tasks.actionPanel.retrySuffix') : ''}`;
      }
    } finally {
      processing.value = false;
      submittingType.value = null;
    }
  }

  return {
    error,
    needsOpinion,
    opinion,
    orderedActions,
    pending,
    pendingMulti,
    pendingTargets,
    processing,
    selectedTargets,
    sheetOpen,
    sheetTitleId,
    submit,
    submittingType,
    toggleTarget,
    trigger,
  };
}
