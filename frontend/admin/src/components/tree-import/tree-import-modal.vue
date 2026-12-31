<script setup lang="ts">
import type { TreeImportAdapter } from '@/api/tree-import';

import { computed, h, ref } from 'vue';

import { $t } from '@/locales';
import { downloadByData } from '@/utils/file/download';
import { useBlobExport } from '@/utils/file/export';
import {
  CheckOutlined,
  CloseOutlined,
  DownloadOutlined,
  FileExcelOutlined,
  FileSearchOutlined,
  ReloadOutlined,
  UploadOutlined,
} from '@antdv-next/icons';
import { useVbenModal } from '@mud/ui/popup';
import {
  Alert,
  Button,
  Empty,
  Spin,
  Table,
  TabPane,
  Tabs,
  Tag,
} from 'antdv-next';

import { buildTreeImportErrorCsv, rawLineOf } from './tree-import-csv';
import { useTreeImport } from './use-tree-import';

const props = withDefaults(
  defineProps<{
    /** 导入通道集合：模板下载 + 两条解析 + 两条入库；经 connectedComponent + setData 打开时可不传 */
    api?: TreeImportAdapter;
    /** 结构名，用于默认文件名 */
    name?: string;
    title?: string;
  }>(),
  { name: '', title: '' },
);

const emit = defineEmits<{ reload: [] }>();

const fileInput = ref<HTMLInputElement>();

/** 经 connectedComponent + setData 打开时，通道与文案在弹窗打开瞬间注入 */
const injected = ref<{
  api?: TreeImportAdapter;
  name?: string;
  title?: string;
}>({});

const adapter = computed<TreeImportAdapter | undefined>(
  () => injected.value.api ?? props.api,
);
const modalTitle = computed(() => injected.value.title || props.title);
const structureName = computed(
  () => injected.value.name || props.name || modalTitle.value,
);

const { exportBlob: exportTemplate, exportLoading: templateLoading } =
  useBlobExport(() => {
    const current = adapter.value;
    return current
      ? current.downloadTemplate()
      : Promise.reject(new Error('导入通道未注入'));
  });
const { exportBlob: exportTreeDraft, exportLoading: treeDraftLoading } =
  useBlobExport(() => {
    const current = adapter.value;
    return current?.downloadTreeTemplate
      ? current.downloadTreeTemplate()
      : Promise.reject(new Error('tree template unsupported'));
  });

const hasTreeDraft = computed(() => !!adapter.value?.downloadTreeTemplate);
const errorFileName = computed(() =>
  $t('pages.common.treeImport.errorFileName', { name: structureName.value }),
);
// 接口未暴露 Content-Disposition（跨域默认不暴露）时回退到带 .xlsx 后缀的文件名
const templateFileName = computed(
  () =>
    `${$t('pages.common.treeImport.templateFileName', {
      name: structureName.value,
    })}.xlsx`,
);
const treeDraftFileName = computed(
  () =>
    `${$t('pages.common.treeImport.treeDraftFileName', {
      name: structureName.value,
    })}.xlsx`,
);

const modalRef = { close: async () => {} };

const {
  activeTab,
  canConfirm,
  errorColumns,
  file,
  fileName,
  handleConfirm,
  handleFileChange,
  importing,
  parseExcel,
  parsing,
  preview,
  previewNodes,
  resetState,
  text,
} = useTreeImport({
  adapter: () => adapter.value,
  closeModal: () => modalRef.close(),
  onReload: () => emit('reload'),
});

const [BasicModal, modalApi] = useVbenModal({
  showCancelButton: false,
  showConfirmButton: false,
  onClosed: resetState,
  onOpenChange(isOpen) {
    if (!isOpen) {
      return null;
    }
    // 通道与文案来自页面 setData 注入的共享数据，页面挂载阶段不再要求必填 props
    injected.value = modalApi.getData<{
      api?: TreeImportAdapter;
      name?: string;
      title?: string;
    }>();
  },
});

modalRef.close = () => modalApi.close();

function rawRow(rowNumber: number) {
  return rawLineOf(text.value, rowNumber);
}

function handleDownloadErrors() {
  downloadByData(
    buildTreeImportErrorCsv({
      activeTab: activeTab.value,
      errors: preview.value?.errors ?? [],
      t: $t,
      text: text.value,
    }),
    `${errorFileName.value}.csv`,
    'text/csv;charset=utf-8',
  );
}
</script>

<template>
  <BasicModal :title="modalTitle" :width="960">
    <div class="flex flex-col gap-3">
      <div class="flex flex-wrap items-center gap-2">
        <Button
          :icon="h(DownloadOutlined)"
          :loading="templateLoading"
          @click="exportTemplate({ fileName: templateFileName })"
        >
          {{ $t('pages.common.treeImport.downloadTemplate') }}
        </Button>
        <Button
          v-if="hasTreeDraft"
          :icon="h(FileExcelOutlined)"
          :loading="treeDraftLoading"
          @click="exportTreeDraft({ fileName: treeDraftFileName })"
        >
          {{ $t('pages.common.treeImport.downloadTreeTemplate') }}
        </Button>
        <span class="text-muted-foreground text-xs">
          {{ $t('pages.common.treeImport.fileHint') }}
        </span>
      </div>

      <Tabs v-model:active-key="activeTab">
        <TabPane key="excel" :tab="$t('pages.common.treeImport.excelTab')">
          <div class="flex flex-col gap-2 pt-1">
            <input
              ref="fileInput"
              accept=".xlsx,.xls"
              class="hidden"
              type="file"
              @change="handleFileChange"
            />
            <div class="flex items-center gap-2">
              <Button
                :disabled="parsing"
                :icon="h(UploadOutlined)"
                @click="fileInput?.click()"
              >
                {{ $t('pages.common.treeImport.selectFile') }}
              </Button>
              <span v-if="fileName" class="truncate text-sm">
                {{ fileName }}
              </span>
              <Button
                :disabled="parsing || !file"
                :icon="h(preview ? ReloadOutlined : FileSearchOutlined)"
                type="primary"
                @click="parseExcel"
              >
                {{
                  preview
                    ? $t('pages.common.treeImport.reparse')
                    : $t('pages.common.treeImport.parse')
                }}
              </Button>
            </div>
          </div>
        </TabPane>
        <TabPane key="text" :tab="$t('pages.common.treeImport.textTab')">
          <div class="flex flex-col gap-2 pt-1">
            <textarea
              v-model="text"
              class="border-border focus:border-primary h-36 w-full rounded-md border p-2 text-sm outline-none"
              :placeholder="$t('pages.common.treeImport.textPlaceholder')"
            ></textarea>
            <span class="text-muted-foreground text-xs">
              {{ $t('pages.common.treeImport.textHint') }}
            </span>
          </div>
        </TabPane>
      </Tabs>

      <Spin :spinning="parsing">
        <div v-if="preview" class="flex flex-col gap-3">
          <div
            class="bg-muted/20 flex flex-wrap items-center gap-x-4 gap-y-1 rounded-lg px-3 py-2 text-sm"
          >
            <span class="font-medium">
              {{ $t('pages.common.treeImport.previewTitle') }}
            </span>
            <span class="text-muted-foreground">
              {{
                $t('pages.common.treeImport.stats', {
                  total: preview.totalRows,
                  valid: preview.validRows,
                  error: preview.errorCount,
                })
              }}
            </span>
          </div>

          <Alert
            v-if="preview.errorCount > 0"
            :message="$t('pages.common.treeImport.fixErrorsHint')"
            class="mb-0"
            type="warning"
          />

          <div class="grid grid-cols-1 gap-3 lg:grid-cols-2">
            <div
              class="border-border max-h-72 overflow-auto rounded-lg border p-2"
            >
              <div
                v-for="node in previewNodes"
                :key="`${node.rowNumber}-${node.path}`"
                class="flex items-center gap-2 py-0.5 text-sm"
                :style="{ paddingLeft: `${(node.depth - 1) * 18}px` }"
              >
                <span class="truncate" :title="node.path">{{ node.name }}</span>
                <Tag v-if="node.isSupplement" color="orange">
                  {{ $t('pages.common.treeImport.supplementNode') }}
                </Tag>
                <Tag v-else color="blue">
                  {{ $t('pages.common.treeImport.newNode') }}
                </Tag>
                <span
                  v-if="node.code"
                  class="text-muted-foreground truncate text-xs"
                >
                  {{ node.code }}
                </span>
                <span class="text-muted-foreground shrink-0 text-xs">
                  #{{ node.order }}
                </span>
              </div>
              <Empty
                v-if="previewNodes.length === 0"
                :description="$t('pages.common.treeImport.emptyNodes')"
                class="py-6"
              />
            </div>

            <div
              class="border-border max-h-72 overflow-auto rounded-lg border p-2"
            >
              <Table
                :columns="errorColumns"
                :data-source="preview.errors"
                :pagination="false"
                :scroll="{ y: 240 }"
                size="small"
              >
                <template #bodyCell="{ column, record }">
                  <template v-if="column.key === 'raw'">
                    {{ rawRow(record.rowNumber) }}
                  </template>
                </template>
              </Table>
              <Empty
                v-if="preview.errors.length === 0"
                :description="$t('pages.common.noData')"
                class="py-6"
              />
            </div>
          </div>
        </div>
      </Spin>
    </div>

    <template #footer>
      <div class="flex w-full items-center justify-between gap-3">
        <Button
          v-if="preview && preview.errorCount > 0"
          :icon="h(DownloadOutlined)"
          size="small"
          @click="handleDownloadErrors"
        >
          {{ $t('pages.common.treeImport.downloadErrors') }}
        </Button>
        <span v-else></span>
        <div class="flex shrink-0 gap-2">
          <Button :icon="h(CloseOutlined)" @click="modalApi.close()">
            {{ $t('pages.common.cancel') }}
          </Button>
          <Button
            :disabled="!canConfirm"
            :icon="h(CheckOutlined)"
            :loading="importing"
            type="primary"
            @click="handleConfirm"
          >
            {{
              importing
                ? $t('pages.common.treeImport.importing')
                : $t('pages.common.treeImport.confirmImport')
            }}
          </Button>
        </div>
      </div>
    </template>
  </BasicModal>
</template>
