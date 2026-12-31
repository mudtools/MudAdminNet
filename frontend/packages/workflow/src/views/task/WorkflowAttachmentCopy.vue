<!--
  附件 + 抄送人（叶子组件）：审批弹窗与发起抽屉共用，避免两份上传/选人实现。
  只依赖目录端口，不反向依赖任务页面或业务端路由。
-->
<script setup lang="ts">
import type { WorkflowDirectoryUser } from '../../core/index.js';

import { computed, ref } from 'vue';

import { Button, Space, Tag } from 'antdv-next';

import { useWorkflowContext } from '../context.js';
import WorkflowUserPicker from './WorkflowUserPicker.vue';

export interface WorkflowAttachmentFile {
  id: string;
  name: string;
}

const props = withDefaults(
  defineProps<{
    copyUsers: WorkflowDirectoryUser[];
    disabled?: boolean;
    files: WorkflowAttachmentFile[];
    showCopy?: boolean;
  }>(),
  { disabled: false, showCopy: false },
);

const emit = defineEmits<{
  'update:copyUsers': [users: WorkflowDirectoryUser[]];
  'update:files': [files: WorkflowAttachmentFile[]];
  validationError: [message: string];
}>();

const context = useWorkflowContext();
// 目录端口可选：宿主未提供上传能力时只展示抄送选择，不渲染附件区
const directory = computed(() => context.api.directory ?? {});
const pickerOpen = ref(false);
const uploading = ref(false);

function openCopyPicker() {
  pickerOpen.value = true;
}

function confirmCopy(users: WorkflowDirectoryUser[]) {
  emit('update:copyUsers', users);
}

function removeCopy(userId: string) {
  emit(
    'update:copyUsers',
    props.copyUsers.filter((user) => user.userId !== userId),
  );
}

async function upload(event: Event) {
  const input = event.target as HTMLInputElement;
  const files = [...(input.files ?? [])];
  input.value = '';
  if (files.length === 0 || !directory.value.uploadFiles) return;
  uploading.value = true;
  try {
    const ids = await directory.value.uploadFiles(files);
    emit('update:files', [
      ...props.files,
      ...files
        .map((file, index) => ({ id: ids[index] ?? '', name: file.name }))
        .filter((file) => file.id),
    ]);
  } catch (cause) {
    emit(
      'validationError',
      cause instanceof Error ? cause.message : '附件上传失败',
    );
  } finally {
    uploading.value = false;
  }
}

function removeFile(id: string) {
  emit(
    'update:files',
    props.files.filter((file) => file.id !== id),
  );
}

defineExpose({
  isUploading: () => uploading.value,
  fileId: () => props.files.map((file) => file.id).join(',') || undefined,
  flowCopyList: () =>
    props.showCopy && props.copyUsers.length > 0
      ? props.copyUsers.map((user) => ({
          userId: user.userId,
          userName: user.userName,
        }))
      : undefined,
});
</script>

<template>
  <div class="space-y-3">
    <div v-if="showCopy" class="space-y-1">
      <div class="mb-1 text-sm text-[var(--ant-color-text-secondary)]">
        抄送人
      </div>
      <Space wrap>
        <Button :disabled="disabled" @click="openCopyPicker">选择抄送人</Button>
        <Tag
          v-for="user in copyUsers"
          :key="user.userId"
          closable
          color="blue"
          @close="removeCopy(user.userId)"
        >
          {{ user.nickName || user.userName }}
        </Tag>
      </Space>
    </div>

    <div v-if="directory.uploadFiles" class="space-y-1">
      <div class="mb-1 text-sm text-[var(--ant-color-text-secondary)]">
        附件
      </div>
      <input
        :disabled="disabled || uploading"
        multiple
        type="file"
        @change="upload"
      />
      <Space class="mt-2" wrap>
        <Tag
          v-for="file in files"
          :key="file.id"
          closable
          @close="removeFile(file.id)"
        >
          {{ file.name }}
        </Tag>
      </Space>
    </div>

    <WorkflowUserPicker
      v-if="pickerOpen"
      v-model:open="pickerOpen"
      multiple
      :selected="copyUsers"
      title="选择抄送人"
      @confirm="confirmCopy"
    />
  </div>
</template>
