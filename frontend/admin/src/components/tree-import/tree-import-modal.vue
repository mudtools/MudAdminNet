<script setup lang="ts">
import type { TreeImportAdapter } from '@/api/tree-import';
import type {
  TreeImportErrorVo,
  TreeImportPreviewVo,
  TreeNodeDraftVo,
} from '@mud/contracts';

import { computed, h, onBeforeUnmount, ref, watch } from 'vue';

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
  message,
  Spin,
  Table,
  TabPane,
  Tabs,
  Tag,
} from 'antdv-next';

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

type TabKey = 'excel' | 'text';

const activeTab = ref<TabKey>('excel');
const file = ref<File | null>(null);
const fileName = ref('');
const text = ref('');
/** 预览结果；入库失败时用服务端返回的错误清单覆盖，便于继续修正 */
const preview = ref<null | TreeImportPreviewVo>(null);
const parsing = ref(false);
const importing = ref(false);
const fileInput = ref<HTMLInputElement>();

let debounceTimer: ReturnType<typeof setTimeout> | undefined;
/** 单调递增的解析请求号：任何输入变化都会作废旧响应，避免旧预览覆盖新结果 */
let parseRequestId = 0;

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

/** 通道在弹窗打开时必然已注入；未注入时抛错走各自的失败分支，避免空引用 */
function requireAdapter(): TreeImportAdapter {
  const current = adapter.value;
  if (!current) {
    throw new Error('导入通道未注入');
  }
  return current;
}

const previewNodes = computed<TreeNodeDraftVo[]>(() => {
  // 按路径排序：父级必然排在子级之前，配合左侧缩进形成预览树
  return [...(preview.value?.nodes ?? [])].sort((a, b) =>
    a.path === b.path ? a.order - b.order : a.path.localeCompare(b.path),
  );
});

const canConfirm = computed(
  () =>
    !importing.value &&
    !!preview.value &&
    preview.value.errorCount === 0 &&
    preview.value.nodes.length > 0,
);

const errorColumns = computed(() => {
  const columns = [
    {
      dataIndex: 'rowNumber',
      key: 'rowNumber',
      title: $t('pages.common.treeImport.errorRow'),
      width: 80,
    },
    {
      dataIndex: 'code',
      key: 'code',
      title: $t('pages.common.treeImport.errorCode'),
      width: 180,
    },
    {
      dataIndex: 'message',
      key: 'message',
      title: $t('pages.common.treeImport.errorReason'),
    },
  ];
  if (activeTab.value === 'text') {
    // 原始列用独立 dataIndex，避免与「行号」列重复绑定 rowNumber
    columns.push({
      dataIndex: 'raw',
      key: 'raw',
      title: $t('pages.common.treeImport.rawRow'),
    });
  }
  return columns;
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

function resetState() {
  activeTab.value = 'excel';
  file.value = null;
  fileName.value = '';
  text.value = '';
  preview.value = null;
  parseRequestId += 1;
  if (debounceTimer !== undefined) {
    clearTimeout(debounceTimer);
    debounceTimer = undefined;
  }
}

function handleFileChange(event: Event) {
  const input = event.target as HTMLInputElement;
  const selected = input.files?.[0] ?? null;
  file.value = selected;
  fileName.value = selected?.name ?? '';
  preview.value = null;
  invalidatePendingParse();
  // 允许重新选择同一个文件
  input.value = '';
}

/** 作废旧解析请求与待触发的防抖任务 */
function invalidatePendingParse() {
  parseRequestId += 1;
  if (debounceTimer !== undefined) {
    clearTimeout(debounceTimer);
    debounceTimer = undefined;
  }
}

async function parseExcel() {
  if (!file.value) {
    message.warning($t('pages.common.treeImport.chooseFileFirst'));
    return;
  }
  await runParse(() => requireAdapter().parseExcel(file.value as File));
}

// 文本通道要求边输入边出预览（防抖后调用）：输入变化立即清空旧预览并作废旧请求
watch(text, () => {
  invalidatePendingParse();
  preview.value = null;
  if (!text.value.trim()) {
    return;
  }
  const requestId = parseRequestId;
  debounceTimer = setTimeout(() => {
    debounceTimer = undefined;
    void runParse(() => requireAdapter().parseText(text.value), requestId);
  }, 400);
});

// 切换通道后旧预览不再对应当前输入，直接清空并丢弃在途响应
watch(activeTab, () => {
  invalidatePendingParse();
  preview.value = null;
});

async function runParse(
  task: () => Promise<TreeImportPreviewVo>,
  requestId = ++parseRequestId,
) {
  parsing.value = true;
  try {
    const result = await task();
    // 仅最新请求可以写入预览，避免旧响应覆盖新结果
    if (requestId !== parseRequestId) {
      return;
    }
    preview.value = result;
  } catch (error) {
    console.error(error);
  } finally {
    parsing.value = false;
  }
}

async function handleConfirm() {
  if (!canConfirm.value) {
    return;
  }
  importing.value = true;
  try {
    const api = requireAdapter();
    const result =
      activeTab.value === 'excel'
        ? await api.importExcel(file.value as File)
        : await api.importText(text.value);
    if (result.success) {
      message.success(
        $t('pages.common.treeImport.importSuccess', {
          count: result.successRows,
        }),
      );
      emit('reload');
      await modalApi.close();
      return;
    }
    // 入库期二次校验失败：零落库，用服务端错误清单替换预览供继续修正
    preview.value = {
      errorCount: result.errorCount,
      errors: result.errors,
      nodes: [],
      totalRows: result.totalRows,
      validRows: 0,
    };
    message.error(
      $t('pages.common.treeImport.importFailed', {
        count: result.errorCount,
      }),
    );
  } catch (error) {
    console.error(error);
  } finally {
    importing.value = false;
  }
}

/** CSV 单元格转义：含分隔符/引号/换行时用双引号包裹并翻倍内部引号 */
function escapeCsvCell(value: string) {
  return /[",\n\r]/.test(value) ? `"${value.replaceAll('"', '""')}"` : value;
}

function rawLineOf(rowNumber: number) {
  return text.value.replace(/\r\n/g, '\n').replace(/\r/g, '\n').split('\n')[
    rowNumber - 1
  ];
}

function buildErrorCsv() {
  const errors: TreeImportErrorVo[] = preview.value?.errors ?? [];
  const withRaw = activeTab.value === 'text';
  const header = [
    $t('pages.common.treeImport.errorRow'),
    $t('pages.common.treeImport.errorCode'),
    $t('pages.common.treeImport.errorReason'),
  ];
  if (withRaw) {
    header.push($t('pages.common.treeImport.rawRow'));
  }
  const lines = errors.map((error) => {
    const cells = [String(error.rowNumber), error.code, error.message];
    if (withRaw) {
      cells.push(rawLineOf(error.rowNumber) ?? '');
    }
    return cells.map(escapeCsvCell).join(',');
  });
  // 表头同样可能含分隔符/引号（如英文文案），逐格转义
  return `\uFEFF${[header.map(escapeCsvCell).join(','), ...lines].join('\n')}`;
}

function handleDownloadErrors() {
  downloadByData(
    buildErrorCsv(),
    `${errorFileName.value}.csv`,
    'text/csv;charset=utf-8',
  );
}

onBeforeUnmount(() => {
  if (debounceTimer !== undefined) {
    clearTimeout(debounceTimer);
  }
});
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
                    {{ rawLineOf(record.rowNumber) }}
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
