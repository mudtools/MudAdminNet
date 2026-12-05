<script setup lang="ts">
import type { PageQuery } from '@/api/common';
import type { OssFile } from '@/api/system/oss/model';
import type { VxeGridInstance, VxeGridListeners } from 'vxe-table';

import { h, onMounted, ref, useTemplateRef } from 'vue';
import { useRouter } from 'vue-router';

import { configInfoByKey } from '@/api/system/config';
import { checkLoginBeforeDownload, ossList, ossRemove } from '@/api/system/oss';
import { Page, useVbenModal } from '@/components';
import {
  addSortParams,
  resolveQueryFormValues,
  useTableQuery,
  withDefaultVxeGridOptions,
} from '@/components/vxe-table';
import { appConfig } from '@/hooks';
import { $t } from '@/locales';
import { useAccessStore } from '@/stores';
import { downloadByUrl } from '@/utils/file/download';
import {
  DeleteOutlined,
  SettingOutlined,
  UploadOutlined,
} from '@antdv-next/icons';
import { useI18n } from '@mud/ui/locales';
import { Image, Popconfirm, Space, Spin, Switch, Tooltip } from 'antdv-next';
import { stringify } from 'qs';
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

// async function handleDownload(row: OssFile) {
//   const downloadSize = ref($t('pages.common.downloadLoading'));
//   const hideLoading = message.loading({
//     content: () => downloadSize.value,
//     duration: 0,
//   });
//   try {
//     const data = await ossDownload(row.ossId, (e) => {
//       // 计算下载进度
//       const percent = Math.floor((e.loaded / e.total!) * 100);
//       // 已经下载
//       const current = calculateFileSize(e.loaded);
//       // 总大小
//       const total = calculateFileSize(e.total!);
//       downloadSize.value = `已下载: ${current}/${total} (${percent}%)`;
//     });
//     downloadByData(data, row.originalName);
//     message.success('下载完成');
//   } finally {
//     hideLoading();
//   }
// }

const { apiURL, clientId } = appConfig;
const accessStore = useAccessStore();

/**
 * 浏览器直接接管下载 相较于axios请求 不会阻塞
 * @param row oss信息
 */
async function handleDownload(row: OssFile) {
  await checkLoginBeforeDownload();

  const params = {
    clientid: clientId,
    Authorization: `Bearer ${accessStore.accessToken}`,
  };

  const downloadLink = `${apiURL}/resource/oss/download/${row.ossId}?${stringify(params)}`;
  // fileName不设置也行 默认会取header里的名称
  downloadByUrl({ fileName: row.fileName, url: downloadLink });
}

async function handleDelete(row: OssFile) {
  await ossRemove([row.ossId]);
  // 取消该行选中状态，避免 reserve 记录残留
  tableRef.value?.setCheckboxRow(row, false);
  await query();
}

function handleMultiDelete() {
  const rows = getCheckedRows();
  const ids = rows.map((row: OssFile) => row.ossId);
  window.modal.confirm({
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
  router.push('/system/oss-config/index');
}

const preview = ref(false);
onMounted(async () => {
  const previewStr = await configInfoByKey('sys.oss.previewListResource');
  preview.value = previewStr === 'true';
});

/**
 * 根据拓展名判断是否是图片
 * @param ext 拓展名
 */
function isImageFile(ext: string) {
  return supportImageList.some((item) =>
    ext.toLocaleLowerCase().includes(item),
  );
}

/**
 * 判断是否是pdf文件
 * @param ext 扩展名
 */
function isPdfFile(ext: string) {
  return ext.toLocaleLowerCase().includes('pdf');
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
                :icon="h(UploadOutlined)"
                @click="fileUploadApi.open"
              >
                {{ $t('pages.system.oss.fileUpload') }}
              </a-button>
              <a-button
                v-access:code="['system:oss:upload']"
                :icon="h(UploadOutlined)"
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
                v-if="preview && isImageFile(row.url)"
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
                v-else-if="preview && isPdfFile(row.url)"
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
                <Popconfirm
                  placement="left"
                  :title="$t('pages.common.deleteConfirm')"
                  @confirm="handleDelete(row)"
                >
                  <action-button
                    danger
                    v-access:code="['system:oss:remove']"
                    @click.stop=""
                  >
                    {{ $t('pages.common.delete') }}
                  </action-button>
                </Popconfirm>
              </Space>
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
