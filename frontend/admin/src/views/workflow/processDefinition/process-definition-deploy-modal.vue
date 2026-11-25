<script setup lang="ts">
import type { UploadFile } from 'antdv-next';

import { ref } from 'vue';

import { workflowDefinitionImport } from '@/api/workflow/definition';
import { useVbenModal } from '@/components';
import { InboxOutlined } from '@antdv-next/icons';
import { message, Upload } from 'antdv-next';

const emit = defineEmits<{ reload: [] }>();

const UploadDragger = Upload.Dragger;

const [BasicModal, modalApi] = useVbenModal({
  onCancel: handleCancel,
  onConfirm: handleSubmit,
});

const fileList = ref<UploadFile[]>([]);

async function handleSubmit() {
  try {
    modalApi.modalLoading(true);
    if (fileList.value.length !== 1) {
      message.warning('请选择一个 JSON 文件后再导入');
      return;
    }
    const data = {
      file: fileList.value[0]!.originFileObj as Blob,
      category: modalApi.getData().category,
    };
    await workflowDefinitionImport(data);
    emit('reload');
    handleCancel();
  } catch (error) {
    console.warn(error);
    // 保留弹窗与已选文件，修正或更换文件后可直接重试。
    message.error('流程导入失败，请检查 JSON 文件后重试');
  } finally {
    modalApi.modalLoading(false);
  }
}

function handleCancel() {
  modalApi.close();
  fileList.value = [];
}
</script>

<template>
  <BasicModal
    :close-on-click-modal="false"
    :fullscreen-button="false"
    title="流程部署"
  >
    <!-- z-index不设置会遮挡模板下载loading -->
    <!-- 手动处理 而不是放入文件就上传 -->
    <UploadDragger
      v-model:file-list="fileList"
      :before-upload="() => false"
      :max-count="1"
      :show-upload-list="true"
      accept="application/json"
    >
      <p class="ant-upload-drag-icon flex items-center justify-center">
        <InboxOutlined class="text-primary size-[48px]" />
      </p>
      <p class="ant-upload-text">点击或者拖拽到此处上传[json]文件</p>
    </UploadDragger>
  </BasicModal>
</template>
