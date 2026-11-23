<!--
  附件上传控件（运行期，受控）：文件经 /workflow/form/upload 落 sys_oss，
  表单值只保存 { ossId, name, url } 引用；提交时后端校验附件存在性与本人上传归属。
-->
<script setup lang="ts">
import type { FlowFormUploadResult } from '@/api/workflow/form';
import type { UploadChangeParam, UploadFile } from 'antdv-next';

import { computed, ref, watch } from 'vue';

import { flowFormUpload } from '@/api/workflow/form';
import { Button, message, Upload } from 'antdv-next';

/** 表单值中的附件引用（与后端 upload 字段校验结构一致） */
export interface FormAttachment {
  name: string;
  ossId: string;
  url?: string;
}

/** 回填值宽容：历史值 ossId 可能是数字 */
interface FormAttachmentInput {
  name?: number | string;
  ossId?: null | number | string;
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
    modelValue?: FormAttachment[] | FormAttachmentInput | null;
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

const fileList = ref<UploadFile<FlowFormUploadResult>[]>([]);

function toAttachments(
  value: FormAttachmentInput | FormAttachmentInput[] | null | undefined,
): FormAttachment[] {
  const items = Array.isArray(value) ? value : value ? [value] : [];
  return items
    .filter((item) => item && String(item.ossId ?? '') !== '')
    .map((item) => ({
      name:
        typeof item.name === 'string' && item.name
          ? item.name
          : String(item.ossId),
      ossId: String(item.ossId),
      url: typeof item.url === 'string' ? item.url : undefined,
    }));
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
function syncFromModel(
  value: FormAttachmentInput | FormAttachmentInput[] | null | undefined,
) {
  if (fileList.value.some((file) => file.status === 'uploading')) {
    return;
  }
  fileList.value = toFileList(toAttachments(value));
}

watch(() => props.modelValue, syncFromModel, { deep: true, immediate: true });

function handleChange({
  fileList: next,
}: UploadChangeParam<UploadFile<FlowFormUploadResult>>) {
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
        ossId: String(response.ossId),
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

async function customRequest(options: any) {
  try {
    const result = await flowFormUpload(options.file);
    options.onSuccess?.(result);
  } catch (error) {
    message.error(error instanceof Error ? error.message : '附件上传失败');
    options.onError?.(
      error instanceof Error ? error : new Error('附件上传失败'),
    );
  }
}

const uploadDisabled = computed(
  () =>
    props.disabled ||
    (props.maxCount > 0 && fileList.value.length >= props.maxCount),
);
</script>

<template>
  <Upload
    v-model:file-list="fileList"
    :accept="accept || undefined"
    :custom-request="customRequest"
    :disabled="disabled"
    :max-count="multiple ? maxCount : 1"
    :multiple="multiple"
    @change="handleChange"
  >
    <Button :disabled="uploadDisabled">{{ placeholder }}</Button>
  </Upload>
</template>
