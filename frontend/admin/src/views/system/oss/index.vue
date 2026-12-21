<script setup lang="ts">
import type { PageQuery } from '@/api/common';
import type { OssFile } from '@/api/system/oss/model';
import type { VxeGridInstance, VxeGridListeners } from 'vxe-table';

import { h, ref, useTemplateRef, watch } from 'vue';
import { useRouter } from 'vue-router';

import {
  ossDownload,
  ossList,
  ossPresignedUrl,
  ossRemove,
} from '@/api/system/oss';
import { Page, useVbenModal } from '@/components';
import {
  addSortParams,
  resolveQueryFormValues,
  useTableQuery,
  withDefaultVxeGridOptions,
} from '@/components/vxe-table';
import { $t } from '@/locales';
import { downloadByData, downloadByUrl } from '@/utils/file/download';
import {
  CloudUploadOutlined,
  DeleteOutlined,
  PictureOutlined,
  SettingOutlined,
} from '@antdv-next/icons';
import { useI18n } from '@mud/ui/locales';
import {
  Empty,
  Image,
  message,
  Modal,
  Space,
  Spin,
  Switch,
  Tooltip,
} from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import { supportImageList } from './constant';
import { columns } from './data';
import fallbackImageBase64 from './fallback-image.txt?raw';
import fileUploadModal from './file-upload-modal.vue';
import imageUploadModal from './image-upload-modal.vue';
import OssSearchForm from './oss-search.vue';

const searchFormRef = ref<InstanceType<typeof OssSearchForm>>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

const tableLoading = ref(false);

const gridOptions = withDefaultVxeGridOptions<OssFile>({
  checkboxConfig: {
    // 高亮
    highlight: true,
    // 翻页时保留选中状态
    reserve: true,
    // 点击行选中
    // trigger: 'row',
  },
  columns,
  height: 'auto',
  keepSource: true,
  pagerConfig: {},
  proxyConfig: {
    showLoading: false,
    ajax: {
      query: async ({ page, sorts }, formValues) => {
        const values = await resolveQueryFormValues(searchFormRef, formValues);
        tableLoading.value = true;
        try {
          const params: PageQuery = {
            pageNum: page.currentPage,
            pageSize: page.pageSize,
            ...values,
          };
          // 添加排序参数
          addSortParams(params, sorts);
          return await ossList(params);
        } finally {
          tableLoading.value = false;
        }
      },
    },
  },
  headerCellConfig: {
    height: 44,
  },
  cellConfig: {
    height: 65,
  },
  rowConfig: {
    keyField: 'ossId',
  },
  sortConfig: {
    // 远程排序
    remote: true,
    // 支持多字段排序 默认关闭
    multiple: false,
  },
  toolbarConfig: {
    slots: {
      buttons: 'toolbar-left',
      tools: 'toolbar-right',
    },
  },
  id: 'system-oss-index',
});

const tableRef = useTemplateRef<VxeGridInstance<OssFile>>('tableRef');
const { query, reload } = useTableQuery(
  searchFormRef,
  tableRef,
  syncCheckedRows,
);
const checkedRows = ref<OssFile[]>([]);

const gridEvents: VxeGridListeners = {
  checkboxAll: syncCheckedRows,
  checkboxChange: syncCheckedRows,
  // 排序 重新请求接口
  sortChange: () => query(),
};

/**
 * 优先走预签名短时直链（URL 不含用户令牌）；权限不足或直链不可用时回退 blob 下载。
 * @param row oss信息
 */
async function handleDownload(row: OssFile) {
  try {
    const url = await ossPresignedUrl(row.ossId);
    if (url) {
      // fileName 不设置也行，默认取 header 里的名称
      downloadByUrl({ fileName: row.originalName, url });
      return;
    }
  } catch {
    // 预签名不可用（无 query 权限 / 网络失败）时降级到 blob
  }
  try {
    const blob = await ossDownload(row.ossId);
    downloadByData(blob, row.originalName);
  } catch (caught) {
    message.error(
      caught instanceof Error && caught.message
        ? caught.message
        : t('pages.system.oss.downloadFailed'),
    );
  }
}

function handleDelete(row: OssFile) {
  Modal.confirm({
    title: t('pages.common.deleteConfirm'),
    okType: 'danger',
    onOk: async () => {
      await ossRemove([row.ossId]);
      // 取消该行选中状态，避免 reserve 记录残留
      tableRef.value?.setCheckboxRow(row, false);
      await query();
    },
  });
}

function handleMultiDelete() {
  const rows = getCheckedRows();
  const ids = rows.map((row: OssFile) => row.ossId);
  Modal.confirm({
    title: t('pages.common.tip'),
    okType: 'danger',
    content: t('pages.common.deleteSelected', { count: ids.length }),
    onOk: async () => {
      await ossRemove(ids);
      // 清除所有选中状态，避免 reserve 记录残留
      tableRef.value?.clearCheckboxRow();
      tableRef.value?.clearCheckboxReserve();
      await query();
    },
  });
}

const router = useRouter();
function handleToSettings() {
  router.push('/system/oss/config');
}

/**
 * 图片/PDF 预览开关是纯前端 UI 偏好，与系统参数 sys.oss.previewListResource（列表可见范围）解耦。
 * 默认开启，选择持久化在 localStorage。
 */
const PREVIEW_STORAGE_KEY = 'mud:admin:oss-preview-image';

function readPreviewPreference(): boolean {
  try {
    return localStorage.getItem(PREVIEW_STORAGE_KEY) !== 'false';
  } catch {
    return true;
  }
}

const preview = ref(readPreviewPreference());
watch(preview, (value) => {
  try {
    localStorage.setItem(PREVIEW_STORAGE_KEY, String(value));
  } catch {
    // 隐私模式等场景写入失败不影响当前会话
  }
});

/**
 * 根据文件后缀判断是否是图片
 * @param suffix 文件后缀
 */
function isImageFile(suffix: string) {
  return supportImageList.some((item) =>
    suffix.toLocaleLowerCase().includes(item),
  );
}

/**
 * 判断是否是 pdf 文件
 * @param suffix 文件后缀
 */
function isPdfFile(suffix: string) {
  return suffix.toLocaleLowerCase().includes('pdf');
}

/**
 * pdf预览 使用浏览器接管
 * @param url 文件地址
 */
function pdfPreview(url: string) {
  window.open(url, '_blank', 'noopener,noreferrer');
}

function handleSearchSubmit(data: Record<string, any>) {
  reload(data);
}

function handleSearchReset() {
  reload();
}

const [ImageUploadModal, imageUploadApi] = useVbenModal({
  connectedComponent: imageUploadModal,
});

const [FileUploadModal, fileUploadApi] = useVbenModal({
  connectedComponent: fileUploadModal,
});

function getCheckedRows() {
  const table = tableRef.value;
  if (!table) {
    return [];
  }
  return [
    ...table.getCheckboxRecords(),
    ...table.getCheckboxReserveRecords(),
  ] as OssFile[];
}

function syncCheckedRows() {
  checkedRows.value = getCheckedRows();
}
</script>

<template>
  <Page :auto-content-height="true">
    <Spin
      :styles="{ root: { height: '100%' }, container: { height: '100%' } }"
      :spinning="tableLoading"
      size="large"
      :delay="300"
    >
      <div class="flex h-full flex-col gap-3">
        <OssSearchForm
          ref="searchFormRef"
          @submit="handleSearchSubmit"
          @reset="handleSearchReset"
        >
          <template #toolbar>
            <Space>
              <a-button
                v-access:code="['system:ossConfig:list']"
                :icon="h(SettingOutlined)"
                @click="handleToSettings"
              >
                {{ $t('pages.system.oss.configManage') }}
              </a-button>
              <a-button
                v-access:code="['system:oss:upload']"
                :icon="h(CloudUploadOutlined)"
                @click="fileUploadApi.open"
              >
                {{ $t('pages.system.oss.fileUpload') }}
              </a-button>
              <a-button
                v-access:code="['system:oss:upload']"
                :icon="h(PictureOutlined)"
                @click="imageUploadApi.open"
              >
                {{ $t('pages.system.oss.imageUpload') }}
              </a-button>
              <a-button
                :icon="h(DeleteOutlined)"
                :disabled="checkedRows.length === 0"
                danger
                type="primary"
                v-access:code="['system:oss:remove']"
                @click="handleMultiDelete"
              >
                {{ $t('pages.common.delete') }}
              </a-button>
            </Space>
          </template>
        </OssSearchForm>
        <div class="bg-card flex-1 overflow-hidden rounded-lg">
          <VxeGrid
            ref="tableRef"
            class="pt-0 pb-2"
            v-bind="gridOptions"
            v-on="gridEvents"
          >
            <template #toolbar-left>
              <div class="text-[16px] font-medium">
                {{ $t('pages.system.oss.list') }}
              </div>
              <div class="text-muted-foreground text-xs">
                {{ $t('pages.system.oss.entryHint') }}
              </div>
            </template>
            <template #toolbar-right>
              <Space>
                <Tooltip :title="$t('pages.system.oss.previewImage')">
                  <Switch v-model:checked="preview" />
                </Tooltip>
              </Space>
            </template>
            <template #url="{ row }">
              <!-- placeholder为图片未加载时显示的占位图 -->
              <!-- fallback为图片加载失败时显示 -->
              <!-- 需要设置key属性 否则切换翻页会有延迟 -->
              <Image
                :key="row.ossId"
                v-if="preview && isImageFile(row.fileSuffix)"
                :src="row.url"
                height="50px"
                :fallback="fallbackImageBase64"
              >
                <template #placeholder>
                  <div class="flex size-full items-center justify-center">
                    <Spin />
                  </div>
                </template>
              </Image>
              <!-- pdf预览 使用浏览器开新窗口 -->
              <span
                v-else-if="preview && isPdfFile(row.fileSuffix)"
                class="icon-[vscode-icons--file-type-pdf2] size-10 cursor-pointer"
                @click.stop="pdfPreview(row.url)"
              ></span>
              <span v-else>{{ row.url }}</span>
            </template>
            <template #action="{ row }">
              <Space>
                <action-button
                  v-access:code="['system:oss:download']"
                  @click="handleDownload(row)"
                >
                  {{ $t('pages.common.download') }}
                </action-button>
                <action-button
                  danger
                  v-access:code="['system:oss:remove']"
                  @click="handleDelete(row)"
                >
                  {{ $t('pages.common.delete') }}
                </action-button>
              </Space>
            </template>
            <template #empty>
              <Empty :description="$t('pages.common.noData')" />
            </template>
            <template #loading>
              <Spin :spinning="true" size="large" />
            </template>
          </VxeGrid>
        </div>
      </div>
    </Spin>
    <ImageUploadModal @reload="() => query()" />
    <FileUploadModal @reload="() => query()" />
  </Page>
</template>
