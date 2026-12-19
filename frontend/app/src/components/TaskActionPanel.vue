<script setup lang="ts">
import type {
  MobileTaskAction,
  MobileTaskActionResult,
  MobileTaskDetail,
  TaskActionType,
} from '@/types/mobile';

import { computed, nextTick, onMounted, ref, watch } from 'vue';

import { Button, Field, showToast } from '@/adapters/mobile-ui';
import MudActionBar from '@/components/MudActionBar.vue';
import MudEmptyState from '@/components/MudEmptyState.vue';
import MudSheet from '@/components/MudSheet.vue';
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

const props = defineProps<{ task: MobileTaskDetail }>();
const emit = defineEmits<{
  claimed: [result: MobileTaskActionResult];
  stale: [];
  success: [result: MobileTaskActionResult];
}>();
const projection = useProjection();
const network = useNetwork();
const runtime = useRuntime();
const processing = ref(false);
const submittingType = ref<null | TaskActionType>(null);
const error = ref('');
const opinion = ref('');
const pendingAction = ref<null | TaskActionType>(null);
const selectedTargets = ref<string[]>([]);
const actionPanelRef = ref<HTMLElement>();
const targetPanelRef = ref<HTMLElement>();
let sheetReturnFocus: HTMLElement | null = null;

// 服务端 actions 只收录可用动作，前端只负责按固定顺序排布与选择目标。
const ACTION_ORDER: TaskActionType[] = [
  'claim',
  'approve',
  'reject',
  'transfer',
  'addSignature',
  'reductionSignature',
];
const ACTION_TONES = {
  addSignature: 'primary',
  approve: 'primary',
  claim: 'primary',
  reductionSignature: 'primary',
  reject: 'danger',
  transfer: 'warning',
} as const;
const SOLID_ACTIONS = new Set<TaskActionType>(['approve', 'claim']);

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
const pendingMulti = computed(() => targetFieldOf(pending.value) === 'userIds');
const sheetOpen = computed({
  get: () => pendingAction.value !== null,
  set: (open: boolean) => {
    if (!open) pendingAction.value = null;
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
  },
);

watch(opinion, (value) => writeDraft(value));

watch(sheetOpen, async (isOpen) => {
  if (isOpen) {
    const activeElement = document.activeElement;
    sheetReturnFocus =
      activeElement instanceof HTMLElement && activeElement !== document.body
        ? activeElement
        : (actionPanelRef.value?.querySelector<HTMLElement>(
            `.${pendingAction.value}-trigger`,
          ) ?? null);
    await nextTick();
    const panel = targetPanelRef.value;
    const firstTarget = panel?.querySelector<HTMLButtonElement>('.target');
    const confirm = panel?.querySelector<HTMLButtonElement>('.van-button');
    (firstTarget ?? confirm ?? panel)?.focus();
    return;
  }
  await nextTick();
  sheetReturnFocus?.focus();
  sheetReturnFocus = null;
});

function handleSheetKeydown(event: KeyboardEvent) {
  if (event.key === 'Escape') {
    event.preventDefault();
    event.stopPropagation();
    pendingAction.value = null;
    return;
  }
  if (event.key !== 'Tab') return;

  const panel = targetPanelRef.value;
  if (!panel) return;
  const focusable = [
    ...panel.querySelectorAll<HTMLElement>(
      'button:not([disabled]), a[href], input:not([disabled]), select:not([disabled]), textarea:not([disabled]), [tabindex]:not([tabindex="-1"])',
    ),
  ].filter((element) => !element.hidden);
  if (!focusable.length) {
    event.preventDefault();
    panel.focus();
    return;
  }

  const first = focusable[0];
  const last = focusable.at(-1);
  const active = document.activeElement;
  if (event.shiftKey && (active === first || !panel.contains(active))) {
    event.preventDefault();
    last?.focus();
  } else if (!event.shiftKey && (active === last || !panel.contains(active))) {
    event.preventDefault();
    first?.focus();
  }
}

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
    pendingAction.value = type;
    return;
  }
  void submit(type);
}

function run(type: TaskActionType, targets: string[], idempotencyKey: string) {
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
    writeDraft('');
    pendingAction.value = null;
    selectedTargets.value = [];
    // 认领后任务仍在待办里且办理人变了，详情必须重载才能拿到同意/驳回等动作。
    if (type === 'claim') emit('claimed', result);
    else emit('success', result);
  } catch (reason) {
    if (reason instanceof TaskStaleError) {
      clearTaskIdempotencyIntentInBrowser(
        runtime.session.namespace,
        props.task.id,
      );
      showToast(reason.message);
      emit('stale');
    } else if (
      getWorkflowTaskErrorCode(reason) === WORKFLOW_TASK_ALREADY_PROCESSED
    ) {
      // 幂等键指纹含 version，任务已被他人办理时版本不变，保留键只会永久复用同一结果。
      clearTaskIdempotencyIntentInBrowser(
        runtime.session.namespace,
        props.task.id,
      );
      showToast(t('pages.app.tasks.actionPanel.alreadyHandled'));
      emit('stale');
    } else {
      error.value = `${errorMessage(reason)}${isWriteRetrySafe(reason) ? t('pages.app.tasks.actionPanel.retrySuffix') : ''}`;
    }
  } finally {
    processing.value = false;
    submittingType.value = null;
  }
}

function isWriteRetrySafe(reason: unknown) {
  return !network.online || isOfflineError(reason) || isTimeoutError(reason);
}
</script>

<template>
  <section
    v-if="!task.readOnly && !task.invalidReason && orderedActions.length"
    ref="actionPanelRef"
    class="action-panel"
    :aria-label="t('pages.app.tasks.actionPanel.panelAria')"
  >
    <div v-if="needsOpinion" class="action-panel__opinion">
      <Field
        v-model="opinion"
        :disabled="processing"
        autosize
        :label="t('pages.app.tasks.actionPanel.opinionLabel')"
        maxlength="500"
        :placeholder="t('pages.app.tasks.actionPanel.opinionPlaceholder')"
        rows="2"
        show-word-limit
        type="textarea"
      />
    </div>
    <p v-if="error" class="action-error" role="alert">{{ error }}</p>

    <div class="action-panel__bar">
      <MudActionBar>
        <Button
          v-for="action in orderedActions"
          :key="action.type"
          :class="`${action.type}-trigger`"
          :disabled="processing"
          :loading="submittingType === action.type"
          :plain="!SOLID_ACTIONS.has(action.type)"
          :type="ACTION_TONES[action.type]"
          @click="trigger(action.type)"
        >
          {{ action.label }}
        </Button>
      </MudActionBar>
    </div>

    <MudSheet
      v-model="sheetOpen"
      :aria-labelledby="sheetTitleId"
      aria-modal="true"
      :tabindex="-1"
    >
      <template #header>
        <h3 v-if="pending" :id="sheetTitleId" class="target-title">
          {{
            t('pages.app.tasks.actionPanel.chooseTarget', {
              label: pending.label,
            })
          }}
        </h3>
      </template>
      <div
        v-if="pending"
        ref="targetPanelRef"
        class="target-panel"
        tabindex="-1"
        @keydown="handleSheetKeydown"
      >
        <p class="hint">{{ t('pages.app.tasks.actionPanel.targetHint') }}</p>
        <button
          v-for="target in pendingTargets"
          :key="target.userId"
          class="target"
          :aria-pressed="selectedTargets.includes(target.userId)"
          :class="{ selected: selectedTargets.includes(target.userId) }"
          type="button"
          @click="toggleTarget(target.userId)"
        >
          {{ target.userName }}
          <span>
            {{
              selectedTargets.includes(target.userId)
                ? t('pages.app.tasks.actionPanel.selected')
                : t('pages.app.tasks.actionPanel.select')
            }}
          </span>
        </button>
        <MudEmptyState
          v-if="!pendingTargets.length"
          :description="t('pages.app.tasks.actionPanel.noTargetDesc')"
          icon="friends-o"
          :title="t('pages.app.tasks.actionPanel.noTargetTitle')"
        />
        <Button
          block
          class="target-confirm"
          :disabled="!selectedTargets.length"
          :loading="processing"
          type="primary"
          @click="submit(pending.type)"
        >
          {{
            t('pages.app.tasks.actionPanel.confirmTarget', {
              label: pending.label,
            })
          }}
        </Button>
      </div>
    </MudSheet>
  </section>
</template>

<style scoped>
.action-panel {
  margin-top: var(--mud-space-4);
}

.action-panel__opinion {
  padding: 0 var(--mud-mobile-page-gutter);
}

.action-panel__bar {
  position: sticky;
  bottom: 0;
  z-index: var(--mud-z-header);
  margin-top: var(--mud-space-3);
}

.action-error {
  padding: 0 var(--mud-mobile-page-gutter);
  margin: var(--mud-space-2) 0 0;
  font-size: var(--mud-font-size-sm);
  line-height: var(--mud-line-height-base);
  color: var(--mud-color-danger);
}

.target-panel {
  padding-bottom: var(--mud-space-2);
}

.target-title {
  margin: 0;
  font-size: var(--mud-font-size-lg);
  font-weight: var(--mud-font-weight-semibold);
  color: var(--mud-color-text);
}

.hint {
  margin: 0 0 var(--mud-space-3);
  font-size: var(--mud-font-size-xs);
  line-height: var(--mud-line-height-relaxed);
  color: var(--mud-color-text-tertiary);
}

.target {
  display: flex;
  align-items: center;
  justify-content: space-between;
  width: 100%;
  min-height: var(--mud-mobile-touch-target);
  padding: 0 var(--mud-space-3);
  margin-top: var(--mud-space-2);
  font-size: var(--mud-font-size-medium);
  color: var(--mud-color-text);
  background: var(--mud-color-surface-sunken);
  border: 1px solid transparent;
  border-radius: var(--mud-radius-md);
}

.target span {
  font-size: var(--mud-font-size-xs);
  color: var(--mud-color-text-tertiary);
}

.target.selected {
  background: var(--mud-color-primary-soft);
  border-color: var(--mud-color-primary);
}

.target.selected span {
  color: var(--mud-color-primary);
}

.target-confirm {
  margin-top: var(--mud-space-4);
}
</style>
