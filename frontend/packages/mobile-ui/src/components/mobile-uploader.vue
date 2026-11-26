<template>
  <VanUploader
    ref="uploaderRef"
    class="mud-mobile-uploader"
    :model-value="modelValue"
    :name="name"
    :accept="accept"
    :capture="capture"
    :multiple="multiple"
    :disabled="disabled || uploading"
    :readonly="readonly"
    :lazy-load="lazyLoad"
    :max-count="maxCount"
    :max-size="maxSize"
    :result-type="resultType"
    :image-fit="imageFit"
    :upload-icon="uploadIcon"
    :upload-text="uploadText"
    :deletable="deletable"
    :reupload="reupload"
    :show-upload="showUpload"
    :preview-size="previewSize"
    :preview-image="previewImage"
    :preview-full-image="previewFullImage"
    :before-read="beforeRead"
    :after-read="handleAfterRead"
    :before-delete="beforeDelete"
    @update:model-value="emit('update:modelValue', $event)"
    @delete="handleDelete"
    @oversize="emit('oversize', $event)"
    @click-upload="emit('clickUpload')"
    @click-preview="emit('clickPreview', $event)"
    @click-reupload="emit('clickReupload', $event)"
    @close-preview="emit('closePreview')"
  >
    <slot />
  </VanUploader>
</template>

<script setup lang="ts">
import { computed, ref } from 'vue';
import { Uploader as VanUploader } from 'vant/es/uploader';
import type {
  UploaderAfterRead as VanUploaderAfterRead,
  UploaderFileListItem as VanUploaderFile,
  UploaderInstance,
} from 'vant/es/uploader';
import type {
  MobileUploaderFile,
  MobileUploaderProps,
} from '../types';

const props = withDefaults(
  defineProps<MobileUploaderProps>(),
  {
    modelValue: () => [],
    name: 'file',
    accept: 'image/*',
    multiple: false,
    disabled: false,
    readonly: false,
    lazyLoad: false,
    maxCount: 9,
    resultType: 'dataUrl',
    uploadIcon: 'photograph',
    uploadText: '上传文件',
    deletable: true,
    reupload: false,
    showUpload: true,
    previewSize: 80,
    previewImage: true,
    previewFullImage: true,
  },
);

const emit = defineEmits<{
  'update:modelValue': [files: MobileUploaderFile[]];
  delete: [
    file: MobileUploaderFile,
    detail: { name: string | number; index: number },
  ];
  oversize: [file: File];
  clickUpload: [];
  clickPreview: [file: MobileUploaderFile];
  clickReupload: [file: MobileUploaderFile];
  closePreview: [];
  uploadSuccess: [file: MobileUploaderFile];
  uploadError: [error: unknown, file: File];
}>();

const uploaderRef = ref<UploaderInstance>();
const pending = ref(new Set<File>());
const uploading = computed(() => pending.value.size > 0);

function normalizeItems(
  item: VanUploaderFile | VanUploaderFile[],
): VanUploaderFile[] {
  return Array.isArray(item) ? item : [item];
}

async function runCustomUpload(file: File) {
  if (!props.customUpload) return;
  pending.value.add(file);
  try {
    const uploaded = await props.customUpload(file);
    const items = props.modelValue.map((item) =>
      item.file === file
        ? { ...item, ...uploaded, status: 'done' as const }
        : item,
    );
    emit('update:modelValue', items);
    emit('uploadSuccess', uploaded);
  } catch (error) {
    const items = props.modelValue.map((item) =>
      item.file === file
        ? { ...item, status: 'failed' as const, message: '上传失败，请重试' }
        : item,
    );
    emit('update:modelValue', items);
    emit('uploadError', error, file);
  } finally {
    pending.value.delete(file);
  }
}

const handleAfterRead: VanUploaderAfterRead = (items, detail) => {
  const list = normalizeItems(items);
  list.forEach((item) => {
    if (item.file) void runCustomUpload(item.file);
  });
  props.afterRead?.(list, detail);
};

function handleDelete(
  file: MobileUploaderFile,
  detail: { name: string | number; index: number },
) {
  emit('delete', file, detail);
}

defineExpose({
  chooseFile: () => uploaderRef.value?.chooseFile(),
  closeImagePreview: () => uploaderRef.value?.closeImagePreview(),
  reuploadFile: (index: number) => uploaderRef.value?.reuploadFile(index),
});
</script>
