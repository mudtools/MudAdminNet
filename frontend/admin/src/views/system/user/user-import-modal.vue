<script setup lang="ts">
import type { UploadFile } from 'antdv-next';

import { h, ref, unref } from 'vue';

import { downloadImportTemplate, userImportData } from '@/api/system/user';
import { useVbenModal } from '@/components';
import { useBlobExport } from '@/utils/file/export';
import { sanitizeNoticeHtml } from '@/utils/sanitize-html';
import { InboxOutlined } from '@antdv-next/icons';
import { useI18n } from '@mud/ui/locales';
import { Switch, Upload } from 'antdv-next';

const emit = defineEmits<{ reload: [] }>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

const UploadDragger = Upload.Dragger;

const [BasicModal, modalApi] = useVbenModal({
  onCancel: handleCancel,
  onConfirm: handleSubmit,
});

const fileList = ref<UploadFile[]>([]);
const checked = ref(false);

async function handleSubmit() {
  try {
    modalApi.modalLoading(true);
    if (fileList.value.length !== 1) {
      handleCancel();
      return;
    }
    const data = {
      file: fileList.value[0]!.originFileObj as Blob,
      updateSupport: unref(checked),
    };
    const { code, msg } = await userImportData(data);
    let modal = window.modal.success;
    if (code === 200) {
      emit('reload');
    } else {
      modal = window.modal.error;
    }
    handleCancel();
    modal({
      content: h('div', {
        class: 'max-h-[260px] overflow-y-auto',
        innerHTML: sanitizeNoticeHtml(msg),
      }),
      title: t('pages.common.tip'),
    });
  } catch (error) {
    console.warn(error);
    modalApi.close();
  } finally {
    modalApi.modalLoading(false);
  }
}

function handleCancel() {
  modalApi.close();
  fileList.value = [];
  checked.value = false;
}

const { exportBlob, exportLoading } = useBlobExport(downloadImportTemplate);
async function handleExport() {
  exportBlob({
    data: {},
    fileName: `${t('pages.system.user.templateFile')}.xlsx`,
  });
}
</script>

<template>
  <BasicModal
    :close-on-click-modal="false"
    :fullscreen-button="false"
    :title="$t('pages.system.user.importTitle')"
  >
    <!-- z-index不设置会遮挡模板下载loading -->
    <!-- 手动处理 而不是放入文件就上传 -->
    <UploadDragger
      v-model:file-list="fileList"
      :before-upload="() => false"
      :max-count="1"
      :show-upload-list="true"
      accept="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet, application/vnd.ms-excel"
    >
      <p class="ant-upload-drag-icon flex items-center justify-center">
        <InboxOutlined class="text-primary size-[48px]" />
      </p>
      <p class="ant-upload-text">
        {{ $t('pages.system.user.uploadHint') }}
      </p>
    </UploadDragger>
    <div class="mt-2 flex flex-col gap-2">
      <div class="flex items-center gap-2">
        <span>{{ $t('pages.system.user.allowedFileTypes') }}</span>
        <a-button
          type="link"
          :loading="exportLoading"
          :disabled="exportLoading"
          @click="handleExport"
        >
          <div class="flex items-center gap-[4px]">
            <span class="icon-[vscode-icons--file-type-excel]"></span>
            <span>{{ $t('pages.system.user.downloadTemplate') }}</span>
          </div>
        </a-button>
      </div>
      <div class="flex items-center gap-2">
        <span :class="{ 'text-red-500': checked }">
          {{ $t('pages.system.user.updateExisting') }}
        </span>
        <Switch v-model:checked="checked" />
      </div>
    </div>
  </BasicModal>
</template>
