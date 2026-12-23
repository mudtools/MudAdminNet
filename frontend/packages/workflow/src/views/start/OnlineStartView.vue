<!--
  在线表单发起独立页视图：与业务表单（如请假）统一为居中卡片整页，不再使用右侧抽屉。
  - 进入即按 definitionId 加载流程定义与在线表单详情；含流程标题、动态表单、抄送、附件
  - 底部操作为「取消 / 保存草稿 / 发起」；成功后停留本页展示成功态，可再发起或返回列表
-->
<script setup lang="ts">
import type {
  StartableDefinition,
  WorkflowDirectoryUser,
  WorkflowExecutionForm,
  WorkflowOnlineStartResult,
} from '../../core/index.js';
import type { WorkflowAttachmentFile } from '../task/WorkflowAttachmentCopy.vue';
import type { StartDraft } from './composables/use-start-draft.js';

import { computed, onMounted, ref, useTemplateRef, watch } from 'vue';

import { Alert, Button, Input, message, Result, Spin, Tag } from 'antdv-next';

import {
  createStartAttemptId,
  createStartIdempotencyKey,
  normalizeFieldPermissions,
  recordWorkflowStartUsage,
} from '../../core/index.js';
import { useWorkflowContext } from '../context.js';
import WorkflowAttachmentCopy from '../task/WorkflowAttachmentCopy.vue';
import StartDraftPrompt from './components/StartDraftPrompt.vue';
import StartFlowPreview from './components/StartFlowPreview.vue';
import {
  isStartDraftStale,
  readStartDraft,
  removeStartDraft,
  startDraftKey,
  writeStartDraft,
} from './composables/use-start-draft.js';
import {
  classifyStartFailure,
  expectedRevisionOf,
  fieldPermissionsOf,
  formVersionIdOf,
  startFailureMessage,
} from './composables/use-start-submit.js';
import FormRender from './FormRender.vue';

const props = withDefaults(
  defineProps<{
    definitionId: string;
    /** 外部（页面 footer）承载操作按钮时置真，隐藏卡片内自带的按钮行 */
    externalFooter?: boolean;
    /** 是否渲染内部标题；宿主已提供页面标题时关闭，避免标题重复 */
    showHeading?: boolean;
    /** 内部标题文案（showHeading 为真时生效） */
    title?: string;
  }>(),
  { externalFooter: false, showHeading: true },
);

const emit = defineEmits<{ cancel: [] }>();

const context = useWorkflowContext();
const storageNamespace = context.namespace?.trim() || 'workflow';

const loading = ref(false);
const loadError = ref('');
const definition = ref<null | StartableDefinition>(null);
const form = ref<null | WorkflowExecutionForm>(null);

const businessTitle = ref('');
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

let token = 0;
let loadToken = 0;
let startAttemptId = createStartAttemptId();
let submitFailed = false;

const headingText = computed(
  () => props.title || definition.value?.flowName || '发起流程',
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

function resetState() {
  businessTitle.value = definition.value ? defaultTitle(definition.value) : '';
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
  if (!dirty || success.value || !definition.value || !formVersionId.value) {
    return;
  }
  writeStartDraft(draftKey(), {
    title: businessTitle.value,
    formData: renderRef.value?.getData() ?? {},
    updatedAt: Date.now(),
    formVersionId: formVersionId.value,
  });
  dirty = false;
}

function saveDraftNow() {
  if (!definition.value) return;
  dirty = true;
  saveDraft();
  if (!dirty) message.success('草稿已保存');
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
  if (definition.value) removeStartDraft(draftKey());
  draftOpen.value = false;
}

/** 详情到位后判定草稿：版本失配只提示，不阻止继续填写。 */
function inspectDraft() {
  if (!definition.value || !formVersionId.value) return;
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
  businessTitle.value = stored.title || businessTitle.value;
  initialData.value = { ...stored.formData };
}

function restartDraft() {
  discardDraft();
  resetState();
  renderRef.value?.reset();
}

async function submit() {
  const item = definition.value;
  // 上传等待与表单校验期间同样置忙：确认按钮连点会发出第二次发起
  if (!item || !formVo.value || submitting.value) return;
  submitting.value = true;
  const current = ++token;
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
        businessTitle: businessTitle.value.trim(),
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
    removeStartDraft(draftKey());
    recordWorkflowStartUsage(storageNamespace, String(item.definitionId));
  } catch (error) {
    submitFailed = true;
    const kind = classifyStartFailure(error);
    submitError.value = startFailureMessage(error, kind);
  } finally {
    if (current === token) submitting.value = false;
  }
}

function restart() {
  resetState();
  renderRef.value?.reset();
}

function cancel() {
  saveDraft();
  emit('cancel');
}

defineExpose({ actionsVisible, cancel, saveDraftNow, submit, submitting });

async function load() {
  const current = ++loadToken;
  loading.value = true;
  loadError.value = '';
  form.value = null;
  try {
    const items = await context.api.start.list();
    if (current !== loadToken) return;
    const item = items.find(
      (candidate: StartableDefinition) =>
        String(candidate.definitionId) === props.definitionId,
    );
    if (!item) {
      loadError.value = '未找到该可发起流程，可能已下线或无权发起';
      return;
    }
    definition.value = item;
    const detail = await context.api.start.loadOnlineForm(props.definitionId);
    if (current !== loadToken) return;
    if (!detail?.form) {
      loadError.value = '该流程未绑定可发起的在线表单';
      return;
    }
    form.value = detail;

    inspectDraft();
  } catch (error) {
    if (current !== loadToken) return;
    if (classifyStartFailure(error) === 'access') {
      loadError.value = '该流程的发起权限已变更，无法继续发起';
      return;
    }
    loadError.value =
      error instanceof Error ? error.message : '在线表单加载失败';
  } finally {
    if (current === loadToken) loading.value = false;
  }
}

watch(
  () => props.definitionId,
  (id) => {
    if (id) void load();
  },
);

onMounted(() => {
  if (props.definitionId) void load();
});
</script>

<template>
  <div class="mx-auto max-w-3xl space-y-4">
    <div v-if="showHeading">
      <h2 class="m-0 text-lg font-semibold">{{ headingText }}</h2>
      <p class="text-muted-foreground mt-1 mb-0 text-sm">
        填写表单信息并提交，提交后按流程流转。
      </p>
    </div>

    <Spin :spinning="loading">
      <Alert v-if="loadError" :message="loadError" show-icon type="error" />

      <Result
        v-else-if="success"
        status="success"
        :sub-title="`实例号 ${success.instanceId} · ${businessTitle}`"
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
          <Button type="text" @click="cancel">返回列表</Button>
        </template>
      </Result>

      <div
        v-else-if="formVo"
        class="rounded-lg border border-[var(--ant-color-border-secondary)] bg-[var(--ant-color-bg-container)] p-5"
      >
        <div class="text-muted-foreground mb-3 flex items-center gap-2 text-xs">
          <span class="text-foreground text-sm font-medium">{{
            definition?.flowName
          }}</span>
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
            v-model:value="businessTitle"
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

        <div v-if="!externalFooter" class="mt-6 flex justify-end gap-2">
          <Button :disabled="submitting" @click="cancel">取消</Button>
          <Button :disabled="submitting" @click="saveDraftNow">保存草稿</Button>
          <Button type="primary" :loading="submitting" @click="submit"
            >发起</Button
          >
        </div>
      </div>

      <Alert
        v-else-if="!loading"
        message="该流程未绑定可发起的在线表单，请联系管理员。"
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
  </div>
</template>
