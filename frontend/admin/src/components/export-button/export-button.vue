<script setup lang="ts">
import type { ExportBlobApi } from '@/utils/file/export';

import { computed, h } from 'vue';

import { useAccess } from '@/components/access';
import { $t } from '@/locales';
import { useBlobExport } from '@/utils/file/export';
import { isRequestNotifiedError } from '@/utils/http/error';
import { DownloadOutlined } from '@antdv-next/icons';
import { message } from 'antdv-next';

interface Props {
  /** 导出接口（`commonExport` 封装） */
  api: ExportBlobApi;
  /** 导出文件名（不含扩展名）；响应头带 Content-Disposition 时以后端为准 */
  fileName: string;
  /** 扩展名，仅用于本地回退文件名 */
  extension?: string;
  /** 权限码；为空则不校验 */
  permission?: string[];
  /** 导出时取筛选参数；返回 null 表示前置校验未通过（组件会静默中止） */
  params?: () =>
    null | Promise<null | Record<string, any>> | Record<string, any>;
  /** 按钮文案 */
  text?: string;
  disabled?: boolean;
  type?: 'default' | 'link' | 'primary' | 'text';
}

const props = withDefaults(defineProps<Props>(), {
  extension: 'xlsx',
  permission: undefined,
  params: undefined,
  text: undefined,
  disabled: false,
  type: 'default',
});

const { hasAccessByCodes } = useAccess();
const visible = computed(
  () => !props.permission?.length || hasAccessByCodes(props.permission),
);

// 包装一层读取最新 props.api，避免 useBlobExport 在 setup 阶段冻结旧 api
const { exportBlob, exportLoading, buildExportFileName } = useBlobExport(
  (data) => props.api(data),
);

async function handleClick() {
  let data: Record<string, any> = {};
  if (props.params) {
    try {
      const params = await props.params();
      // 前置校验未通过（如未选择业务表单）：由调用方给出提示后返回 null
      if (!params) {
        return;
      }
      data = params;
    } catch (error) {
      console.error(error);
      if (!isRequestNotifiedError(error)) {
        message.error($t('common.export.failed'));
      }
      return;
    }
  }
  exportBlob({
    data,
    fileName: buildExportFileName(props.fileName, props.extension),
  });
}
</script>

<template>
  <a-button
    v-if="visible"
    :disabled="disabled || exportLoading"
    :icon="h(DownloadOutlined)"
    :loading="exportLoading"
    :type="type"
    @click="handleClick"
  >
    {{ text ?? $t('pages.common.export') }}
  </a-button>
</template>
