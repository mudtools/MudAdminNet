<script setup lang="ts">
import type {
  AiKnowledgeCatalogAgent,
  AiKnowledgeCatalogDetail,
  AiKnowledgeCatalogDocument,
  AiKnowledgeCatalogItem,
} from '@mud/contracts/ai';
import type { AiKnowledgeApi } from '@mud/core/ai';
import type { TableColumnsType } from 'antdv-next';

import { computed, onMounted, ref, watch } from 'vue';

import { ReloadOutlined, SearchOutlined } from '@antdv-next/icons';
import { formatDate } from '@mud/foundation';
import { formatFileSize } from '@mud/foundation/document';
import { Button, Empty, Input, Spin, Table, Tag, Tooltip } from 'antdv-next';

/**
 * 业务端只读知识库浏览器（PC）。
 * 只负责展示与下载，不读应用单例；数据与权限由调用方注入。
 *
 * 状态口径：
 * - 浏览（目录/详情/文档列表）只需菜单权限 `ai:knowledge:apply`，由 `canBrowse` 注入；
 * - 原文下载额外要求 `ai:knowledge:read`，由 `downloadDocument` 是否注入决定；
 * - 单个知识库是否可下载还受服务端 `canRead` 裁决（共享但未授原文读取的库不可下载）；
 * - 服务端只允许下载已就绪文档，未就绪行不展示下载入口。
 */
const props = withDefaults(
  defineProps<{
    api: AiKnowledgeApi;
    /** 是否具备浏览能力（`ai:knowledge:apply`）；false 时不发必然 403 的请求 */
    canBrowse?: boolean;
    /** 行级下载能力；缺省视为不可下载 */
    canDownload?: (document: AiKnowledgeCatalogDocument) => boolean;
    /** 原文下载；缺省不展示下载入口 */
    downloadDocument?: (document: AiKnowledgeCatalogDocument) => Promise<void>;
    /** 引用回跳目标文档：选中知识库后翻到所在页并高亮 */
    focusDocumentId?: null | number | string;
    /** 引用回跳目标知识库：加载后优先选中该项 */
    focusKnowledgeId?: null | number | string;
    /** 「用 AI 提问」入口；缺省不展示（平台未接入对话时） */
    openChat?: (agentId: number | string) => void;
  }>(),
  { canBrowse: true },
);

/** 与后端分页口径保持一致 */
const PAGE_SIZE = 10;

const keyword = ref('');
/** 上次生效的搜索词：用于区分「没有可用知识库」与「搜索无结果」 */
const appliedKeyword = ref('');
const loading = ref(false);
const loadError = ref('');
const items = ref<AiKnowledgeCatalogItem[]>([]);
const selectedId = ref<null | number | string>(null);
const detail = ref<AiKnowledgeCatalogDetail | null>(null);
const documents = ref<AiKnowledgeCatalogDocument[]>([]);
const detailLoading = ref(false);
const detailError = ref('');
const downloadingId = ref<null | number | string>(null);
const documentPage = ref(1);
/** 引用回跳命中的文档：翻到所在页并高亮 */
const highlightDocumentId = ref<null | number | string>(null);

/** 列表与详情各用自增序号丢弃过期响应，避免快速切换时旧结果覆盖新结果 */
let listSeq = 0;
let detailSeq = 0;

const activeItem = computed(
  () => items.value.find((item) => item.id === selectedId.value) ?? null,
);

/** 服务端逐库裁决：未授予原文读取的知识库即使有权限码也不可下载 */
const downloadReady = computed(
  () => Boolean(props.downloadDocument) && detail.value?.canRead !== false,
);

/** 当前库关联的已发布智能体：详情优先，列表兜底（详情未到位时也能提前给出入口状态） */
const chatAgents = computed<AiKnowledgeCatalogAgent[]>(
  () => detail.value?.agents ?? activeItem.value?.agents ?? [],
);
const chatAgent = computed(() => chatAgents.value[0] ?? null);
const chatHint = computed(() =>
  chatAgent.value
    ? `直接向「${chatAgent.value.agentName}」提问；对话的知识范围由该智能体绑定的知识库决定`
    : '尚未接入智能体：请联系管理员将该知识库绑定到已发布智能体后再提问',
);

/** 直达已绑定该知识库的智能体会话；无智能体时不跳转，避免落到空对话 */
function startChat() {
  if (chatAgent.value) {
    props.openChat?.(chatAgent.value.agentId);
  }
}

const columns = computed<TableColumnsType<AiKnowledgeCatalogDocument>>(() => {
  const base: TableColumnsType<AiKnowledgeCatalogDocument> = [
    { dataIndex: 'fileName', key: 'fileName', title: '文件', ellipsis: true },
    { key: 'state', title: '可用状态', width: 110 },
    { dataIndex: 'chunkCount', key: 'chunkCount', title: '分段', width: 80 },
    { key: 'fileSize', title: '大小', width: 100 },
    { key: 'createTime', title: '上传时间', width: 170 },
  ];
  if (downloadReady.value) {
    base.push({ key: 'action', title: '操作', width: 90 });
  }
  return base;
});

const pagination = computed(() => ({
  current: documentPage.value,
  hideOnSinglePage: true,
  pageSize: PAGE_SIZE,
  showSizeChanger: false,
  showTotal: (total: number) => `共 ${total} 个文档`,
}));

/** 雪花 ID 在 URL query 中是字符串，比较时统一按字符串 */
function sameId(
  left: null | number | string | undefined,
  right: null | number | string | undefined,
) {
  return left !== null && left !== undefined && left !== ''
    ? String(left) === String(right)
    : false;
}

/** 引用回跳：定位到目标文档所在页并高亮；目标不在当前库时不高亮 */
function applyFocusDocument(list: AiKnowledgeCatalogDocument[]) {
  highlightDocumentId.value = null;
  if (props.focusDocumentId === null || props.focusDocumentId === undefined) {
    return;
  }
  const index = list.findIndex((item) =>
    sameId(item.id, props.focusDocumentId),
  );
  if (index < 0) {
    return;
  }
  highlightDocumentId.value = list[index]!.id;
  documentPage.value = Math.floor(index / PAGE_SIZE) + 1;
}

function rowClassName(record: AiKnowledgeCatalogDocument) {
  return sameId(record.id, highlightDocumentId.value) ? 'bg-primary/5' : '';
}

/** 右侧占位文案：知识库列表为空时不再提示「请选择左侧知识库」 */
const placeholderText = computed(() => {
  if (loadError.value) {
    return '知识库列表加载失败';
  }
  if (items.value.length > 0) {
    return '请选择左侧知识库';
  }
  return appliedKeyword.value ? '没有匹配的知识库' : '暂无可浏览的知识库';
});

function errorMessage(error: unknown, fallback: string) {
  return error instanceof Error && error.message ? error.message : fallback;
}

function resetDetail() {
  detailSeq += 1;
  detail.value = null;
  documents.value = [];
  detailError.value = '';
  detailLoading.value = false;
  documentPage.value = 1;
  highlightDocumentId.value = null;
}

async function load() {
  if (!props.canBrowse) {
    return;
  }
  const seq = ++listSeq;
  loading.value = true;
  loadError.value = '';
  try {
    const result = await props.api.list(keyword.value.trim() || undefined);
    if (seq !== listSeq) {
      return;
    }
    items.value = result;
    appliedKeyword.value = keyword.value.trim();
    // 引用回跳优先命中目标知识库，其次保留当前选中，最后回落到第一项
    const target =
      result.find((item) => sameId(item.id, props.focusKnowledgeId)) ??
      result.find((item) => sameId(item.id, selectedId.value)) ??
      result[0];
    if (target) {
      void select(target);
    } else {
      selectedId.value = null;
      resetDetail();
    }
  } catch (error) {
    if (seq !== listSeq) {
      return;
    }
    items.value = [];
    loadError.value = errorMessage(error, '知识库列表加载失败');
    selectedId.value = null;
    resetDetail();
  } finally {
    if (seq === listSeq) {
      loading.value = false;
    }
  }
}

async function select(item: AiKnowledgeCatalogItem) {
  selectedId.value = item.id;
  documentPage.value = 1;
  const seq = ++detailSeq;
  detailLoading.value = true;
  detailError.value = '';
  detail.value = null;
  documents.value = [];
  try {
    const [nextDetail, nextDocuments] = await Promise.all([
      props.api.detail(item.id),
      props.api.documents(item.id),
    ]);
    if (seq !== detailSeq) {
      return;
    }
    detail.value = nextDetail;
    documents.value = nextDocuments;
    applyFocusDocument(nextDocuments);
  } catch (error) {
    if (seq !== detailSeq) {
      return;
    }
    detailError.value = errorMessage(error, '知识库详情加载失败');
  } finally {
    if (seq === detailSeq) {
      detailLoading.value = false;
    }
  }
}

function handleKeywordInput(value: string) {
  keyword.value = value;
  if (!value) {
    void load();
  }
}

function canDownloadRow(document: AiKnowledgeCatalogDocument) {
  return (
    downloadReady.value &&
    document.status === 'Ready' &&
    (props.canDownload?.(document) ?? true)
  );
}

async function download(document: AiKnowledgeCatalogDocument) {
  if (!props.downloadDocument || downloadingId.value !== null) {
    return;
  }
  downloadingId.value = document.id;
  try {
    await props.downloadDocument(document);
  } finally {
    downloadingId.value = null;
  }
}

/** 合并「解析状态 + 向量同步状态」，避免就绪但索引失败被展示成可用 */
function documentState(document: AiKnowledgeCatalogDocument) {
  if (document.status === 'Failed') {
    return {
      color: 'red',
      hint: '文档解析失败，不参与问答',
      label: '解析失败',
    };
  }
  if (document.status !== 'Ready') {
    return { color: 'blue', hint: '正在解析文档内容', label: '解析中' };
  }
  if (document.vectorSyncStatus === 'Failed') {
    return {
      color: 'red',
      hint: '向量索引失败，暂不参与检索',
      label: '索引失败',
    };
  }
  if (document.vectorSyncStatus !== 'Synced') {
    return { color: 'gold', hint: '正在写入向量索引', label: '索引中' };
  }
  return { color: 'green', hint: '已完成解析与向量索引', label: '可用' };
}

function itemSummary(item: AiKnowledgeCatalogItem) {
  if (item.documentCount === 0) {
    return { color: 'bg-muted-foreground/40', text: '暂无文档' };
  }
  if (item.readyDocumentCount === item.documentCount) {
    return {
      color: 'bg-emerald-500',
      text: `${item.documentCount} 个文档就绪`,
    };
  }
  return {
    color: 'bg-amber-500',
    text: `${item.readyDocumentCount} / ${item.documentCount} 个文档就绪`,
  };
}

function handleTableChange(next: { current?: number }) {
  documentPage.value = next.current ?? 1;
}

/** 同一页面内从对话跳到另一条引用时，路由 query 变化要重新定位 */
watch(
  () => [props.focusKnowledgeId, props.focusDocumentId],
  ([nextKnowledgeId], [previousKnowledgeId]) => {
    if (sameId(nextKnowledgeId, previousKnowledgeId)) {
      applyFocusDocument(documents.value);
      return;
    }
    const matched = items.value.find((item) =>
      sameId(item.id, nextKnowledgeId),
    );
    if (matched) {
      void select(matched);
    } else {
      void load();
    }
  },
);

onMounted(load);
</script>

<template>
  <div class="flex min-h-0 flex-1 flex-col">
    <!-- 无浏览权限：直接给说明，不发必然 403 的请求 -->
    <div
      v-if="!props.canBrowse"
      class="bg-card border-border flex min-h-0 flex-1 items-center justify-center rounded-lg border"
    >
      <Empty
        description="当前账号没有「知识库浏览」权限（ai:knowledge:apply），请联系管理员在角色权限中授予后重新进入"
      >
        <template #image>
          <span
            class="icon-[lucide--lock] text-muted-foreground size-10"
          ></span>
        </template>
      </Empty>
    </div>

    <div v-else class="flex min-h-0 flex-1 gap-3">
      <aside
        class="bg-card border-border flex w-72 shrink-0 flex-col overflow-hidden rounded-lg border"
      >
        <div class="border-border flex items-center gap-2 border-b p-3">
          <Input
            allow-clear
            placeholder="搜索知识库名称"
            :value="keyword"
            @press-enter="load"
            @update:value="handleKeywordInput"
          >
            <template #prefix>
              <SearchOutlined class="text-muted-foreground" />
            </template>
          </Input>
          <Tooltip title="刷新">
            <Button :loading="loading" type="text" @click="load">
              <template #icon><ReloadOutlined /></template>
            </Button>
          </Tooltip>
        </div>

        <div class="min-h-0 flex-1 overflow-y-auto p-2">
          <div v-if="loadError" class="py-8">
            <Empty
              :description="loadError"
              :image="Empty.PRESENTED_IMAGE_SIMPLE"
            >
              <Button size="small" @click="load">重试</Button>
            </Empty>
          </div>
          <div
            v-else-if="loading && items.length === 0"
            class="flex min-h-[160px] items-center justify-center"
          >
            <Spin />
          </div>
          <div v-else-if="items.length === 0" class="py-8">
            <Empty
              :description="
                appliedKeyword ? '没有匹配的知识库' : '暂无可用知识库'
              "
              :image="Empty.PRESENTED_IMAGE_SIMPLE"
            />
          </div>
          <div v-else class="space-y-1" :class="{ 'opacity-60': loading }">
            <button
              v-for="item in items"
              :key="item.id"
              class="w-full rounded-lg px-3 py-2 text-left transition"
              :class="
                item.id === selectedId
                  ? 'bg-primary/10 text-primary'
                  : 'hover:bg-muted'
              "
              type="button"
              @click="select(item)"
            >
              <div class="truncate text-sm font-medium">{{ item.name }}</div>
              <div class="text-muted-foreground truncate text-xs">
                {{ item.description || '暂无描述' }}
              </div>
              <div
                class="text-muted-foreground mt-1 flex items-center gap-1.5 text-xs"
              >
                <span
                  class="size-1.5 shrink-0 rounded-full"
                  :class="itemSummary(item).color"
                ></span>
                {{ itemSummary(item).text }}
              </div>
            </button>
          </div>
        </div>
      </aside>

      <section
        class="bg-card border-border flex min-h-0 min-w-0 flex-1 flex-col overflow-hidden rounded-lg border"
      >
        <template v-if="detailError">
          <div class="flex min-h-0 flex-1 items-center justify-center">
            <Empty
              :description="detailError"
              :image="Empty.PRESENTED_IMAGE_SIMPLE"
            >
              <Button size="small" @click="activeItem && select(activeItem)">
                重试
              </Button>
            </Empty>
          </div>
        </template>

        <template v-else-if="detail || detailLoading">
          <div
            class="border-border flex shrink-0 flex-col gap-2 border-b px-4 py-3"
          >
            <div class="flex min-w-0 items-center gap-2">
              <span
                class="icon-[lucide--library] text-primary size-4 shrink-0"
              ></span>
              <h3 class="min-w-0 truncate text-base font-semibold">
                {{ detail?.name || activeItem?.name || '知识库' }}
              </h3>
              <div class="ml-auto flex shrink-0 items-center gap-2">
                <Tag v-if="!downloadReady">仅浏览</Tag>
                <Tooltip v-if="openChat" :title="chatHint">
                  <Button
                    :disabled="!chatAgent"
                    size="small"
                    type="primary"
                    @click="startChat"
                  >
                    用 AI 提问
                  </Button>
                </Tooltip>
              </div>
            </div>
            <p
              class="text-muted-foreground truncate text-xs"
              :title="detail?.description || activeItem?.description || ''"
            >
              {{ detail?.description || activeItem?.description || '暂无描述' }}
            </p>
            <div
              v-if="detail"
              class="text-muted-foreground flex flex-wrap items-center gap-x-3 gap-y-1 text-xs"
            >
              <span>文档 {{ detail.documentCount }}</span>
              <span class="text-emerald-600">
                可用 {{ detail.readyDocumentCount }}
              </span>
              <span v-if="detail.syncingDocumentCount > 0">
                处理中 {{ detail.syncingDocumentCount }}
              </span>
              <span v-if="detail.failedDocumentCount > 0" class="text-red-500">
                失败 {{ detail.failedDocumentCount }}
              </span>
              <span v-if="detail.updateTime" class="ml-auto">
                更新于 {{ formatDate(detail.updateTime, 'YYYY-MM-DD HH:mm') }}
              </span>
            </div>
            <p
              v-if="detail && !downloadReady"
              class="bg-muted text-muted-foreground rounded-md px-2 py-1 text-xs"
            >
              当前知识库未授予原文下载权限，仅可浏览目录与文档列表。
            </p>
          </div>

          <div class="min-h-0 flex-1 overflow-y-auto p-3">
            <div
              v-if="detailLoading"
              class="flex min-h-[280px] items-center justify-center"
            >
              <Spin />
            </div>
            <Table
              v-else-if="documents.length > 0"
              :columns="columns"
              :data-source="documents"
              :pagination="pagination"
              :row-class-name="rowClassName"
              :row-key="(record: AiKnowledgeCatalogDocument) => record.id"
              :scroll="{ x: 'max-content' }"
              size="small"
              @change="handleTableChange"
            >
              <template #bodyCell="{ column, record }">
                <template v-if="column.key === 'fileName'">
                  <div
                    class="truncate font-medium"
                    :title="(record as AiKnowledgeCatalogDocument).fileName"
                  >
                    {{ (record as AiKnowledgeCatalogDocument).fileName }}
                  </div>
                </template>
                <template v-else-if="column.key === 'state'">
                  <Tooltip
                    :title="
                      documentState(record as AiKnowledgeCatalogDocument).hint
                    "
                  >
                    <Tag
                      :color="
                        documentState(record as AiKnowledgeCatalogDocument)
                          .color
                      "
                    >
                      {{
                        documentState(record as AiKnowledgeCatalogDocument)
                          .label
                      }}
                    </Tag>
                  </Tooltip>
                </template>
                <template v-else-if="column.key === 'fileSize'">
                  {{
                    formatFileSize(
                      (record as AiKnowledgeCatalogDocument).fileSize,
                    )
                  }}
                </template>
                <template v-else-if="column.key === 'createTime'">
                  {{
                    formatDate(
                      (record as AiKnowledgeCatalogDocument).createTime ??
                        undefined,
                      'YYYY-MM-DD HH:mm',
                    ) || '-'
                  }}
                </template>
                <template v-else-if="column.key === 'action'">
                  <Button
                    v-if="canDownloadRow(record as AiKnowledgeCatalogDocument)"
                    :loading="
                      downloadingId ===
                      (record as AiKnowledgeCatalogDocument).id
                    "
                    size="small"
                    type="link"
                    @click="download(record as AiKnowledgeCatalogDocument)"
                  >
                    下载
                  </Button>
                  <span v-else class="text-muted-foreground text-xs">—</span>
                </template>
              </template>
            </Table>
            <div v-else class="flex min-h-[280px] items-center justify-center">
              <Empty
                description="该知识库还没有可用文档，文档完成解析与向量化后会出现在这里"
                :image="Empty.PRESENTED_IMAGE_SIMPLE"
              />
            </div>
          </div>
        </template>

        <div v-else class="flex min-h-0 flex-1 items-center justify-center">
          <Empty
            :description="placeholderText"
            :image="Empty.PRESENTED_IMAGE_SIMPLE"
          />
        </div>
      </section>
    </div>
  </div>
</template>
