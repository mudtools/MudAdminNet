<!--
  附件上传控件（运行期，受控）：文件经 /workflow/form/upload 落 sys_oss，
  表单值只保存 { ossId, name, url } 引用；提交时后端校验附件存在性与本人上传归属。
-->
<script setup lang="ts">
import type { UploadChangeParam, UploadFile } from 'antdv-next';

import type { WorkflowFormUploadResult } from '../../../core/index.js';

import { computed, getCurrentInstance, inject, ref, watch } from 'vue';

import { Button, message, Upload } from 'antdv-next';

import {
  registerFormUploadTask,
  workflowFormRuntimeKey,
} from '../form-runtime';

/** 表单值中的附件引用（与后端 upload 字段校验结构一致） */
export interface FormAttachment {
  name: string;
  ossId: string;
  url?: string;
}

const props = withDefaults(
  defineProps<{
    /** 允许的文件类型（如 .pdf,.png；空表示不限制） */
    accept?: string;
    /** 是否禁用（字段权限 readonly 或整表只读时注入） */
    disabled?: boolean;
    /** 最多文件数 */
    maxCount?: number;
    /** 表单值 */
    modelValue?: FormAttachment[] | null;
    /** 是否允许多文件 */
    multiple?: boolean;
    /** 按钮文案 */
    placeholder?: string;
  }>(),
  {
    accept: '',
    disabled: false,
    maxCount: 5,
    multiple: true,
    modelValue: undefined,
    placeholder: '选择文件',
  },
);

const emit = defineEmits<{
  'update:modelValue': [value: FormAttachment[]];
}>();

const fileList = ref<UploadFile<WorkflowFormUploadResult>[]>([]);
const instance = getCurrentInstance();
const formApi = inject(workflowFormRuntimeKey, null);

function toAttachments(value?: FormAttachment[] | null): FormAttachment[] {
  return (value ?? []).filter(
    (item) => typeof item.ossId === 'string' && item.ossId !== '',
  );
}

function toFileList(attachments: FormAttachment[]) {
  return attachments.map((item) => ({
    name: item.name,
    status: 'done' as const,
    uid: `oss-${item.ossId}`,
    url: item.url,
  }));
}

/** 上传中的文件不能被外部回写覆盖（否则进度项会消失） */
function syncFromModel(value?: FormAttachment[] | null) {
  if (fileList.value.some((file) => file.status === 'uploading')) {
    return;
  }
  fileList.value = toFileList(toAttachments(value));
}

watch(() => props.modelValue, syncFromModel, { deep: true, immediate: true });

function handleChange({
  fileList: next,
}: UploadChangeParam<UploadFile<WorkflowFormUploadResult>>) {
  fileList.value = next;
  const existing = toAttachments(props.modelValue);
  const attachments: FormAttachment[] = [];
  for (const file of next) {
    if (file.status !== 'done') {
      continue;
    }
    const response = file.response;
    if (response?.ossId) {
      attachments.push({
        name: response.fileName || file.name,
        ossId: response.ossId,
        url: response.url,
      });
      continue;
    }
    const matched = existing.find((item) => `oss-${item.ossId}` === file.uid);
    if (matched) {
      attachments.push(matched);
    }
  }
  emit('update:modelValue', attachments);
}

interface UploadRequestOptionsLike {
  file: Blob | File | string;
  filename?: string;
  onError?: (error: Error) => void;
  onSuccess?: (result: WorkflowFormUploadResult) => void;
}

function toUploadFile(options: UploadRequestOptionsLike): File {
  if (options.file instanceof File) return options.file;
  const fallbackName =
    options.file instanceof Blob ? 'file' : String(options.file || 'file');
  return new File([options.file], options.filename || fallbackName);
}

function customRequest(options: UploadRequestOptionsLike) {
  const root =
    instance?.proxy?.$el instanceof HTMLElement
      ? instance.proxy.$el.closest<HTMLElement>('[data-workflow-form-root]')
      : null;
  const task = (async () => {
    try {
      if (!formApi) {
        throw new Error('未提供工作流表单上传能力');
      }
      const result = await formApi.upload(toUploadFile(options));
      options.onSuccess?.(result);
    } catch (error) {
      message.error(error instanceof Error ? error.message : '附件上传失败');
      options.onError?.(
        error instanceof Error ? error : new Error('附件上传失败'),
      );
    }
  })();
  registerFormUploadTask(root, task);
}

const effectiveMaxCount = computed(() => (props.multiple ? props.maxCount : 1));

const uploadDisabled = computed(
  () =>
    props.disabled ||
    (effectiveMaxCount.value > 0 &&
      fileList.value.length >= effectiveMaxCount.value),
);
</script>

<template>
  <Upload
    v-model:file-list="fileList"
    :accept="accept || undefined"
    :custom-request="customRequest"
    :disabled="disabled"
    :max-count="effectiveMaxCount"
    :multiple="multiple"
    @change="handleChange"
  >
    <Button :disabled="uploadDisabled">{{ placeholder }}</Button>
  </Upload>
</template>
