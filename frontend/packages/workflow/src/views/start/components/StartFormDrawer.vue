﻿<!--
  发起抽屉：标题 → 动态表单（字段权限）→ 抄送 → 附件 → 发起 → 成功态。
  - 修订号只用详情返回的 startContext.designRevision
  - 成功后停留抽屉：可「再发起一条」；「查看待办」仅在宿主提供 openTaskList 时显示
-->
<script setup lang="ts">
import type {
  StartableDefinition,
  WorkflowDirectoryUser,
  WorkflowExecutionForm,
  WorkflowOnlineStartResult,
} from '../../../core/index.js';
import type { WorkflowAttachmentFile } from '../../task/WorkflowAttachmentCopy.vue';
import type { StartDraft } from '../composables/use-start-draft.js';

import { computed, onBeforeUnmount, ref, useTemplateRef, watch } from 'vue';

import {
  Alert,
  Button,
  Drawer,
  Input,
  message,
  Result,
  Spin,
  Tag,
} from 'antdv-next';

import {
  createStartAttemptId,
  createStartIdempotencyKey,
  normalizeFieldPermissions,
  recordWorkflowStartUsage,
} from '../../../core/index.js';
import { useWorkflowContext } from '../../context.js';
import WorkflowAttachmentCopy from '../../task/WorkflowAttachmentCopy.vue';
import {
  isStartDraftStale,
  readStartDraft,
  removeStartDraft,
  startDraftKey,
  writeStartDraft,
} from '../composables/use-start-draft.js';
import {
  classifyStartFailure,
  expectedRevisionOf,
  fieldPermissionsOf,
  formVersionIdOf,
  startFailureMessage,
} from '../composables/use-start-submit.js';
import FormRender from '../FormRender.vue';
import StartDraftPrompt from './StartDraftPrompt.vue';
import StartFlowPreview from './StartFlowPreview.vue';

const props = defineProps<{
  definition?: StartableDefinition | null;
  error?: string;
  form?: WorkflowExecutionForm | null;
  loading?: boolean;
  namespace: string;
  open: boolean;
}>();

const emit = defineEmits<{
  accessFailed: [error: unknown];
  close: [];
  restart: [];
  revisionConflict: [];
  started: [result: WorkflowOnlineStartResult];
}>();

const context = useWorkflowContext();
const title = ref('');
const initialData = ref<Record<string, unknown>>({});
const submitting = ref(false);
const submitError = ref('');
const restoredFromDraft = ref(false);
const draft = ref<StartDraft>();
const draftOpen = ref(false);
const draftStale = ref(false);
const draftMode = ref<'confirm' | 'prompt'>('prompt');
const previewOpen = ref(false);
const success = ref<WorkflowOnlineStartResult>();
const copyUsers = ref<WorkflowDirectoryUser[]>([]);
const files = ref<WorkflowAttachmentFile[]>([]);
const attachmentsRef = ref<InstanceType<typeof WorkflowAttachmentCopy>>();
const renderRef = useTemplateRef<InstanceType<typeof FormRender>>('renderRef');

let dirty = false;
let draftTimer: ReturnType<typeof setTimeout> | undefined;
let inspectedKey = '';
let token = 0;
let startAttemptId = createStartAttemptId();
let submitFailed = false;

const formVo = computed(() => props.form?.form);
const formVersionId = computed(() => formVersionIdOf(props.form));
const revision = computed(() => expectedRevisionOf(props.form));
const fieldPermissions = computed(() =>
  normalizeFieldPermissions(
    fieldPermissionsOf(props.form) ?? props.definition?.fieldPermissions,
  ),
);
const canViewTaskList = computed(() => Boolean(context.openTaskList));

function defaultTitle(item: StartableDefinition) {
  return `${item.flowName ?? '流程'} - ${new Date().toLocaleDateString()}`;
}

function draftKey() {
  return props.definition
    ? startDraftKey(props.namespace, props.definition)
    : '';
}

function resetState() {
  title.value = props.definition ? defaultTitle(props.definition) : '';
  initialData.value = {};
  restoredFromDraft.value = false;
  submitError.value = '';
  success.value = undefined;
  copyUsers.value = [];
  files.value = [];
  dirty = false;
  startAttemptId = createStartAttemptId();
  submitFailed = false;
}

function saveDraft() {
  if (draftTimer) {
    clearTimeout(draftTimer);
    draftTimer = undefined;
  }
  if (!dirty || success.value || !props.definition || !formVersionId.value) {
    return;
  }
  writeStartDraft(draftKey(), {
    title: title.value,
    formData: renderRef.value?.getData() ?? {},
    updatedAt: Date.now(),
    formVersionId: formVersionId.value,
  });
  dirty = false;
}

function markDirty() {
  dirty = true;
  if (submitFailed) {
    submitFailed = false;
    startAttemptId = createStartAttemptId();
  }
  if (draftTimer) clearTimeout(draftTimer);
  draftTimer = setTimeout(saveDraft, 400);
}

function discardDraft() {
  dirty = false;
  draftMode.value = 'prompt';
  if (props.definition) removeStartDraft(draftKey());
  draftOpen.value = false;
}

/** 详情到位后判定草稿：版本失配只提示，不阻止继续填写。 */
function inspectDraft() {
  if (!props.definition || !formVersionId.value) return;
  const stored = readStartDraft(draftKey());
  if (!stored) {
    resetState();
    return;
  }
  draft.value = stored;
  draftStale.value = isStartDraftStale(stored, formVersionId.value);
  draftMode.value = 'prompt';
  draftOpen.value = true;
}

function continueDraft() {
  // 旧版本草稿不静默恢复：先进入确认模式，由用户选择按新版本继续或清空重填
  if (draftStale.value && draftMode.value === 'prompt') {
    draftMode.value = 'confirm';
    return;
  }
  const stored = draft.value;
  draftOpen.value = false;
  draftMode.value = 'prompt';
  if (!stored) return;
  restoredFromDraft.value = true;
  title.value = stored.title || title.value;
  initialData.value = { ...stored.formData };
}

function restartDraft() {
  discardDraft();
  resetState();
  renderRef.value?.reset();
}

async function submit() {
  const item = props.definition;
  // 上传等待与表单校验期间同样置忙：确认按钮连点会发出第二次发起
  if (!item || !formVo.value || submitting.value) return;
  submitting.value = true;
  const current = ++token;
  try {
    submitError.value = '';
    if (!title.value.trim()) {
      message.warning('请输入流程标题');
      return;
    }
    if (!revision.value) {
      submitError.value = '流程信息已过期，请重新打开该流程后再发起';
      emit('revisionConflict');
      return;
    }
    const renderer = renderRef.value;
    await renderer?.waitForUploads();
    if (!(await renderer?.validate())) {
      message.warning('请完善表单必填项');
      return;
    }
    const result = await context.api.start.startOnline(
      {
        definitionId: String(item.definitionId),
        expectedRevision: revision.value,
        businessTitle: title.value.trim(),
        formData: renderer?.getData() ?? {},
        ...(attachmentsRef.value?.fileId()
          ? { fileId: attachmentsRef.value.fileId() }
          : {}),
        ...(attachmentsRef.value?.flowCopyList()
          ? { flowCopyList: attachmentsRef.value.flowCopyList() }
          : {}),
      },
      {
        idempotencyKey: createStartIdempotencyKey(
          String(item.definitionId),
          startAttemptId,
        ),
      },
    );
    if (current !== token) return;
    startAttemptId = createStartAttemptId();
    submitFailed = false;
    success.value = result;
    dirty = false;
    if (props.definition) {
      removeStartDraft(draftKey());
      recordWorkflowStartUsage(
        props.namespace,
        String(props.definition.definitionId),
      );
    }
    emit('started', result);
  } catch (error) {
    submitFailed = true;
    const kind = classifyStartFailure(error);
    if (kind === 'access') {
      emit('accessFailed', error);
      return;
    }
    submitError.value = startFailureMessage(error, kind);
    if (kind === 'revision') {
      emit('revisionConflict');
    }
  } finally {
    if (current === token) submitting.value = false;
  }
}

function restart() {
  resetState();
  emit('restart');
}

function close() {
  saveDraft();
  emit('close');
}

// 打开/切换流程时只重置一次；详情刷新（修订冲突后）必须保留用户输入与错误提示
watch(
  () =>
    [
      props.open,
      props.definition ? String(props.definition.definitionId) : '',
    ] as const,
  ([open]) => {
    if (!open) {
      saveDraft();
      return;
    }
    inspectedKey = '';
    resetState();
  },
  { immediate: true },
);

watch(
  () => props.form,
  (form) => {
    if (!props.open || !form?.form) {
      return;
    }
    const key = draftKey();
    if (!key || key === inspectedKey) {
      return;
    }
    inspectedKey = key;
    inspectDraft();
  },
  { immediate: true },
);

onBeforeUnmount(() => {
  saveDraft();
});
</script>

<template>
  <Drawer
    :open="open"
    :width="560"
    destroy-on-close
    placement="right"
    :title="definition?.flowName || '发起流程'"
    @close="close"
  >
    <Spin :spinning="loading">
      <Alert v-if="error" :message="error" show-icon type="error">
        <template #action>
          <Button size="small" @click="emit('restart')">重试</Button>
        </template>
      </Alert>

      <Result
        v-else-if="success"
        status="success"
        :sub-title="`实例号 ${success.instanceId} · ${title}`"
        title="发起成功"
      >
        <template #extra>
          <Button
            v-if="canViewTaskList"
            type="primary"
            @click="context.openTaskList?.('waiting')"
          >
            查看待办
          </Button>
          <Button
            :type="canViewTaskList ? 'default' : 'primary'"
            @click="restart"
          >
            再发起一条
          </Button>
          <Button type="text" @click="close">关闭</Button>
        </template>
      </Result>

      <template v-else-if="formVo">
        <div class="text-muted-foreground mb-3 flex items-center gap-2 text-xs">
          <Tag v-if="formVo.version">{{ formVo.version }}</Tag>
          <Tag>在线表单</Tag>
          <span v-if="definition?.categoryName">{{
            definition.categoryName
          }}</span>
          <div class="flex-1" />
          <Button size="small" type="link" @click="previewOpen = true"
            >流程预览</Button
          >
        </div>

        <Alert
          v-if="submitError"
          :message="submitError"
          show-icon
          type="error"
          class="mb-3"
        />

        <div class="mb-4">
          <div class="text-muted-foreground mb-1 text-sm">
            <span class="text-destructive mr-1">*</span>流程标题
            <span
              v-if="restoredFromDraft"
              class="text-muted-foreground ml-2 text-xs"
            >
              已恢复本地草稿
            </span>
          </div>
          <Input
            v-model:value="title"
            allow-clear
            :maxlength="1000"
            placeholder="请输入流程标题"
            @update:value="markDirty"
          />
        </div>

        <FormRender
          ref="renderRef"
          :content="formVo.formContent"
          :field-permissions="fieldPermissions"
          :model-value="initialData"
          @change="markDirty"
        />

        <div class="mt-4">
          <WorkflowAttachmentCopy
            ref="attachmentsRef"
            v-model:copy-users="copyUsers"
            v-model:files="files"
            :disabled="submitting"
            show-copy
            @validation-error="submitError = $event"
          />
        </div>

        <div class="mt-6 flex items-center gap-2">
          <Button type="primary" :loading="submitting" @click="submit"
            >发起</Button
          >
          <Button :disabled="submitting" @click="restartDraft">清空</Button>
        </div>
      </template>

      <Alert
        v-else
        message="该流程未绑定可发起的在线表单，请从业务流程页面发起。"
        show-icon
        type="info"
      />
    </Spin>

    <StartDraftPrompt
      :mode="draftMode"
      :open="draftOpen"
      :stale="draftStale"
      :title="draft?.title || ''"
      :updated-at="draft?.updatedAt ?? 0"
      @continue="continueDraft"
      @discard="restartDraft"
      @restart="restartDraft"
      @update:open="draftOpen = $event"
    />

    <StartFlowPreview
      v-model:open="previewOpen"
      :definition-id="definition ? String(definition.definitionId) : undefined"
    />
  </Drawer>
</template>
