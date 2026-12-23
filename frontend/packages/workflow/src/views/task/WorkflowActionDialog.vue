<script setup lang="ts">
import type {
  FlowTaskInfo,
  NextNodeInfo,
  WorkflowDirectoryUser,
  WorkflowExecutionForm,
  WorkflowTaskAction,
} from '../../core/index.js';
import type { WorkflowTaskActionInput } from '../composables/use-workflow-task-actions.js';
import type { WorkflowAttachmentFile } from './WorkflowAttachmentCopy.vue';

import { computed, reactive, ref, useSlots, watch } from 'vue';

import { FormActionBar } from '@mud/ui/business';
import {
  Alert,
  Button,
  Input,
  Modal,
  Select,
  Space,
  Spin,
  Tag,
  TextArea,
} from 'antdv-next';

import { hasNodeButton, normalizeFieldPermissions } from '../../core/index.js';
import { useWorkflowContext } from '../context.js';
import FormRender from '../start/FormRender.vue';
import WorkflowAttachmentCopy from './WorkflowAttachmentCopy.vue';
import WorkflowUserPicker from './WorkflowUserPicker.vue';

const props = defineProps<{
  busy?: boolean;
  executionForm?: null | WorkflowExecutionForm;
  formData?: Record<string, unknown>;
  mode: WorkflowTaskAction;
  open: boolean;
  task: FlowTaskInfo;
  variables?: Record<string, unknown>;
}>();

const emit = defineEmits<{
  submit: [input: WorkflowTaskActionInput];
  'update:open': [open: boolean];
}>();

const { api } = useWorkflowContext();
const slots = useSlots();
const draft = reactive<WorkflowTaskActionInput>({});
const formRef = ref<InstanceType<typeof FormRender>>();
const rejectNodes = ref<NextNodeInfo[]>([]);
const nextNodes = ref<NextNodeInfo[]>([]);
const transferUser = ref<WorkflowDirectoryUser>();
const copyUsers = ref<WorkflowDirectoryUser[]>([]);
const uploadedFiles = ref<WorkflowAttachmentFile[]>([]);
const attachmentsRef = ref<InstanceType<typeof WorkflowAttachmentCopy>>();
const assigneeUsers = ref<Record<string, WorkflowDirectoryUser[]>>({});
const picker = ref<{
  allowUserIds?: string[];
  multiple: boolean;
  nodeCode?: string;
  open: boolean;
  selected: WorkflowDirectoryUser[];
}>();
const nodeLoading = ref(false);
const nodeError = ref('');
const validationError = ref('');
/** 上传等待与表单校验期间本地置忙，避免确认按钮被连点发出第二次办理 */
const submitting = ref(false);
let nodeToken = 0;

const title = computed(() => {
  const labels: Record<WorkflowTaskAction, string> = {
    approve: props.task.applyNode ? '提交申请' : '同意办理',
    claim: '认领任务',
    reject: '驳回任务',
    transfer: '转办任务',
  };
  return labels[props.mode];
});

const showCopy = computed(() => hasNodeButton(props.task, 'copy'));
const hasFormEditorSlot = computed(() => Boolean(slots['form-editor']));
const formContent = computed(
  () => props.executionForm?.form?.formContent ?? '',
);
const editFieldPermissions = computed(() =>
  normalizeFieldPermissions(
    props.executionForm?.fieldPermissions ??
      props.executionForm?.form?.startContext?.fieldPermissions,
  ),
);
/** 审批/驳回节点的在线表单默认提供可编辑表单；业务可通过 form-editor 插槽覆盖。 */
const showDefaultEditor = computed(
  () =>
    (props.mode === 'approve' || props.mode === 'reject') &&
    props.task.formCustom === 'Y' &&
    !hasFormEditorSlot.value &&
    Boolean(formContent.value),
);
const showReadonlyHint = computed(
  () =>
    (props.mode === 'approve' || props.mode === 'reject') &&
    props.task.formCustom === 'Y' &&
    !hasFormEditorSlot.value &&
    !formContent.value,
);
const assigneeNodes = computed(() =>
  nextNodes.value.filter(
    (node) => node.nodeCode && Boolean(node.permissionFlag?.trim()),
  ),
);

watch(
  () => props.open,
  (open) => {
    if (!open) return;
    Object.keys(draft).forEach((key) => {
      delete draft[key as keyof WorkflowTaskActionInput];
    });
    draft.formData = props.formData ? { ...props.formData } : undefined;
    draft.variables = props.variables;
    rejectNodes.value = [];
    nextNodes.value = [];
    transferUser.value = undefined;
    copyUsers.value = [];
    assigneeUsers.value = {};
    uploadedFiles.value = [];
    validationError.value = '';
    nodeError.value = '';
    void loadNodes();
  },
  { immediate: true },
);

async function loadNodes(): Promise<void> {
  if (!props.open || props.mode === 'transfer') return;
  const token = ++nodeToken;
  nodeLoading.value = true;
  nodeError.value = '';
  try {
    const result =
      props.mode === 'reject'
        ? await api.task.getBackNodes(
            props.task.id,
            props.task.nodeCode ?? undefined,
          )
        : hasNodeButton(props.task, 'pop')
          ? await api.task.getNextNodes({ taskId: props.task.id })
          : [];
    if (token !== nodeToken) return;
    if (props.mode === 'reject') rejectNodes.value = result;
    else nextNodes.value = result;
  } catch (cause) {
    if (token === nodeToken) {
      nodeError.value =
        cause instanceof Error ? cause.message : '节点信息加载失败';
    }
  } finally {
    if (token === nodeToken) nodeLoading.value = false;
  }
}

function openTransferPicker(): void {
  picker.value = {
    multiple: false,
    open: true,
    selected: transferUser.value ? [transferUser.value] : [],
  };
}

function openAssigneePicker(node: NextNodeInfo): void {
  if (!node.nodeCode) return;
  picker.value = {
    allowUserIds: node.permissionFlag?.split(',').filter(Boolean),
    multiple: true,
    nodeCode: node.nodeCode,
    open: true,
    selected: assigneeUsers.value[node.nodeCode] ?? [],
  };
}

function confirmPicker(users: WorkflowDirectoryUser[]): void {
  const value = picker.value;
  if (!value) return;
  if (value.nodeCode) {
    assigneeUsers.value[value.nodeCode] = users;
  } else if (value.multiple) {
    copyUsers.value = users;
  } else {
    transferUser.value = users[0];
  }
}

async function submit(): Promise<void> {
  if (props.busy || submitting.value) return;
  submitting.value = true;
  try {
    await collectSubmitInput();
  } finally {
    submitting.value = false;
  }
}

async function collectSubmitInput(): Promise<void> {
  validationError.value = '';
  if (props.mode === 'transfer' && !transferUser.value) {
    validationError.value = '请选择转办人员';
    return;
  }
  if (props.mode === 'reject' && !draft.message?.trim()) {
    validationError.value = '请填写驳回意见';
    return;
  }
  for (const node of assigneeNodes.value) {
    if (!assigneeUsers.value[node.nodeCode!]?.length) {
      validationError.value = `请选择「${node.nodeName || node.nodeCode}」的办理人`;
      return;
    }
  }
  if (attachmentsRef.value?.isUploading()) {
    validationError.value = '附件正在上传，请稍后提交';
    return;
  }
  if (showDefaultEditor.value) {
    const renderer = formRef.value;
    await renderer?.waitForUploads();
    if (!(await renderer?.validate())) {
      validationError.value = '请完善表单必填项';
      return;
    }
    if (!props.open) return;
    draft.formData = renderer?.getData() ?? draft.formData;
  }
  emit('submit', {
    ...draft,
    assigneeMap: Object.fromEntries(
      Object.entries(assigneeUsers.value).map(([nodeCode, users]) => [
        nodeCode,
        users.map((user) => user.userId).join(','),
      ]),
    ),
    fileId: attachmentsRef.value?.fileId(),
    flowCopyList: attachmentsRef.value?.flowCopyList(),
    message: draft.message?.trim() || undefined,
    userId: transferUser.value?.userId,
  });
}
</script>

<template>
  <Modal
    :confirm-loading="busy"
    :footer="null"
    :mask-closable="!busy && !submitting"
    :open="open"
    :title="title"
    width="680px"
    @update:open="emit('update:open', $event)"
  >
    <Spin :spinning="nodeLoading">
      <div class="space-y-4">
        <slot
          v-if="hasFormEditorSlot"
          name="form-editor"
          :form-data="draft.formData"
          :task="task"
        />
        <FormRender
          v-else-if="showDefaultEditor"
          ref="formRef"
          :content="formContent"
          :disabled="false"
          :field-permissions="editFieldPermissions"
          :model-value="draft.formData ?? {}"
        />
        <Alert
          v-else-if="showReadonlyHint"
          message="当前节点在线表单内容未加载，无法在此修改表单内容。"
          show-icon
          type="info"
        />

        <Alert v-if="nodeError" :message="nodeError" show-icon type="warning" />
        <Alert
          v-if="validationError"
          :message="validationError"
          show-icon
          type="error"
        />

        <div v-if="mode === 'transfer'">
          <div class="mb-1 text-sm text-[var(--ant-color-text-secondary)]">
            转办人员
          </div>
          <Button :disabled="busy" @click="openTransferPicker">
            {{
              transferUser?.nickName || transferUser?.userName || '选择转办人员'
            }}
          </Button>
        </div>

        <div v-if="mode === 'reject' && rejectNodes.length > 0">
          <div class="mb-1 text-sm text-[var(--ant-color-text-secondary)]">
            驳回节点
          </div>
          <Select
            v-model:value="draft.nodeCode"
            allow-clear
            :options="
              rejectNodes
                .filter((node) => node.nodeCode)
                .map((node) => ({
                  label: node.nodeName || node.nodeCode,
                  value: node.nodeCode,
                }))
            "
            placeholder="默认驳回到上一节点，也可指定节点"
            style="width: 100%"
          />
        </div>

        <div
          v-for="(node, index) in assigneeNodes"
          :key="node.nodeCode ?? index"
          class="space-y-1"
        >
          <div class="text-sm text-[var(--ant-color-text-secondary)]">
            {{ node.nodeName || node.nodeCode }}办理人
          </div>
          <Space wrap>
            <Button :disabled="busy" @click="openAssigneePicker(node)"
              >选择人员</Button
            >
            <Tag
              v-for="user in assigneeUsers[node.nodeCode!] || []"
              :key="user.userId"
              color="blue"
            >
              {{ user.nickName || user.userName }}
            </Tag>
          </Space>
        </div>

        <div>
          <div class="mb-1 text-sm text-[var(--ant-color-text-secondary)]">
            {{ mode === 'reject' ? '驳回意见' : '办理意见' }}
            <span v-if="mode === 'reject'" class="text-[var(--ant-color-error)]"
              >*</span
            >
          </div>
          <TextArea
            v-model:value="draft.message"
            :auto-size="{ minRows: 3, maxRows: 6 }"
            :disabled="busy"
            :maxlength="500"
            :placeholder="
              mode === 'reject' ? '请说明驳回原因' : '可填写办理意见'
            "
            show-count
          />
        </div>

        <WorkflowAttachmentCopy
          ref="attachmentsRef"
          v-model:copy-users="copyUsers"
          v-model:files="uploadedFiles"
          :disabled="busy"
          :show-copy="showCopy && mode === 'approve'"
          @validation-error="validationError = $event"
        />

        <div v-if="mode === 'approve'">
          <div class="mb-1 text-sm text-[var(--ant-color-text-secondary)]">
            通知配置
          </div>
          <Input
            v-model:value="draft.notice"
            :disabled="busy"
            placeholder="可选，通知渠道或接收人配置"
          />
        </div>
      </div>
    </Spin>

    <FormActionBar class="mt-6">
      <Button :disabled="busy" @click="emit('update:open', false)">取消</Button>
      <Button
        :disabled="submitting"
        :loading="busy"
        :type="mode === 'reject' ? 'primary' : 'primary'"
        @click="submit"
      >
        {{ title }}
      </Button>
    </FormActionBar>

    <WorkflowUserPicker
      v-if="picker"
      v-model:open="picker.open"
      :allow-user-ids="picker.allowUserIds"
      :multiple="picker.multiple"
      :selected="picker.selected"
      :title="picker.nodeCode ? '选择节点办理人' : undefined"
      @confirm="confirmPicker"
    />
  </Modal>
</template>
