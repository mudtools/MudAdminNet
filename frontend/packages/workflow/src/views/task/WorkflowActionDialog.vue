<script setup lang="ts">
import type {
  FlowTaskInfo,
  NextNodeInfo,
  WorkflowDirectoryUser,
  WorkflowTaskAction,
} from '../../core/index.js';
import type { WorkflowTaskActionInput } from '../composables/use-workflow-task-actions.js';

import { computed, reactive, ref, watch } from 'vue';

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

import { hasNodeButton } from '../../core/index.js';
import { useWorkflowContext } from '../context.js';
import WorkflowUserPicker from './WorkflowUserPicker.vue';

const props = defineProps<{
  busy?: boolean;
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
const draft = reactive<WorkflowTaskActionInput>({});
const rejectNodes = ref<NextNodeInfo[]>([]);
const nextNodes = ref<NextNodeInfo[]>([]);
const transferUser = ref<WorkflowDirectoryUser>();
const copyUsers = ref<WorkflowDirectoryUser[]>([]);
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
const uploadedFiles = ref<{ id: string; name: string }[]>([]);
const uploading = ref(false);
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

function openCopyPicker(): void {
  picker.value = {
    multiple: true,
    open: true,
    selected: copyUsers.value,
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

async function upload(event: Event): Promise<void> {
  const input = event.target as HTMLInputElement;
  const files = [...(input.files ?? [])];
  input.value = '';
  if (files.length === 0 || !api.directory.uploadFiles) return;
  uploading.value = true;
  validationError.value = '';
  try {
    const ids = await api.directory.uploadFiles(files);
    uploadedFiles.value.push(
      ...files
        .map((file, index) => ({ id: ids[index] ?? '', name: file.name }))
        .filter((file) => file.id),
    );
  } catch (cause) {
    validationError.value =
      cause instanceof Error ? cause.message : '附件上传失败';
  } finally {
    uploading.value = false;
  }
}

function removeFile(id: string): void {
  uploadedFiles.value = uploadedFiles.value.filter((file) => file.id !== id);
}

function submit(): void {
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
  if (uploading.value) {
    validationError.value = '附件正在上传，请稍后提交';
    return;
  }
  emit('submit', {
    ...draft,
    assigneeMap: Object.fromEntries(
      Object.entries(assigneeUsers.value).map(([nodeCode, users]) => [
        nodeCode,
        users.map((user) => user.userId).join(','),
      ]),
    ),
    fileId: uploadedFiles.value.map((file) => file.id).join(',') || undefined,
    flowCopyList:
      showCopy.value && copyUsers.value.length > 0
        ? copyUsers.value.map((user) => ({
            userId: user.userId,
            userName: user.userName,
          }))
        : undefined,
    message: draft.message?.trim() || undefined,
    userId: transferUser.value?.userId,
  });
}
</script>

<template>
  <Modal
    :confirm-loading="busy"
    :footer="null"
    :mask-closable="!busy"
    :open="open"
    :title="title"
    width="680px"
    @update:open="emit('update:open', $event)"
  >
    <Spin :spinning="nodeLoading">
      <div class="space-y-4">
        <Alert
          v-if="props.task.formCustom === 'Y'"
          message="当前展示在线表单只读快照；组合根可通过 form-editor 插槽提供编辑表单。"
          show-icon
          type="info"
        />
        <slot name="form-editor" :form-data="draft.formData" :task="task" />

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

        <div v-if="showCopy && mode === 'approve'">
          <div class="mb-1 text-sm text-[var(--ant-color-text-secondary)]">
            抄送人
          </div>
          <Space wrap>
            <Button :disabled="busy" @click="openCopyPicker">选择抄送人</Button>
            <Tag
              v-for="user in copyUsers"
              :key="user.userId"
              closable
              color="blue"
              @close="
                copyUsers = copyUsers.filter(
                  (row) => row.userId !== user.userId,
                )
              "
            >
              {{ user.nickName || user.userName }}
            </Tag>
          </Space>
        </div>

        <div v-if="api.directory.uploadFiles">
          <div class="mb-1 text-sm text-[var(--ant-color-text-secondary)]">
            附件
          </div>
          <input
            :disabled="busy || uploading"
            multiple
            type="file"
            @change="upload"
          />
          <Space class="mt-2" wrap>
            <Tag
              v-for="file in uploadedFiles"
              :key="file.id"
              closable
              @close="removeFile(file.id)"
            >
              {{ file.name }}
            </Tag>
          </Space>
        </div>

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

    <div class="mt-6 flex justify-end gap-2">
      <Button :disabled="busy" @click="emit('update:open', false)">取消</Button>
      <Button
        :loading="busy"
        :type="mode === 'reject' ? 'primary' : 'primary'"
        @click="submit"
      >
        {{ title }}
      </Button>
    </div>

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
