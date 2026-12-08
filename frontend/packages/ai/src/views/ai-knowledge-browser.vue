<script setup lang="ts">
import type {
  AiKnowledgeCatalogDetail,
  AiKnowledgeCatalogDocument,
  AiKnowledgeCatalogItem,
} from '@mud/contracts/ai';
import type { AiKnowledgeApi } from '@mud/core/ai';
import type { TableColumnsType } from 'antdv-next';

import type { AiDialogPlatform } from './types';

import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue';

import { ReloadOutlined, SearchOutlined } from '@antdv-next/icons';
import { formatDate } from '@mud/foundation';
import { formatFileSize } from '@mud/foundation/document';
import {
  Button,
  Drawer,
  Empty,
  Input,
  Spin,
  Table,
  Tag,
  Tooltip,
} from 'antdv-next';

import AiDialog from './ai-dialog.vue';

/**
 * 业务端只读知识库浏览器（PC）。
 * 只负责展示、下载与库内问答入口，不读应用单例；数据、权限与对话平台由调用方注入。
 *
 * 状态口径：
 * - 浏览（目录/详情/文档列表）只需菜单权限 `ai:knowledge:apply`，由 `canBrowse` 注入；
 * - 原文下载额外要求 `ai:knowledge:read`，由 `downloadDocument` 是否注入决定；
 * - 库内问答要求 `ai:chat:use` + 注入 `chatPlatform`，作用域恒为当前单库；
 * - 单个知识库是否可下载还受服务端 `canRead` 裁决（共享但未授原文读取的库不可下载）；
 * - 服务端只允许下载已就绪文档，未就绪行不展示下载入口。
 */
const props = withDefaults(
  defineProps<{
    api: AiKnowledgeApi;
    /** 是否具备浏览能力（`ai:knowledge:apply`）；false 时不发必然 403 的请求 */
    canBrowse?: boolean;
    /** 是否可发起库内问答（`ai:chat:use`）；缺省视为可用，实际还要求注入 `chatPlatform` */
    canChat?: boolean;
    /** 行级下载能力；缺省视为不可下载 */
    canDownload?: (document: AiKnowledgeCatalogDocument) => boolean;
    /** 库内问答平台能力；缺省不展示提问入口 */
    chatPlatform?: AiDialogPlatform;
    /** 原文下载；缺省不展示下载入口 */
    downloadDocument?: (document: AiKnowledgeCatalogDocument) => Promise<void>;
    /** 引用回跳目标文档：选中知识库后翻到所在页并高亮 */
    focusDocumentId?: null | number | string;
    /** 引用回跳目标知识库：加载后优先选中该项 */
    focusKnowledgeId?: null | number | string;
  }>(),
  { canBrowse: true, canChat: true },
);

/** 目录页大小（与后端默认值一致）；文档页大小与后端默认值一致 */
const PAGE_SIZE = 20;
const DOCUMENT_PAGE_SIZE = 50;
/** 引用定位最多翻多少页，避免目标不在当前库时无界请求 */
const FOCUS_MAX_PAGES = 10;
/** 搜索防抖：连续输入只在停顿后发一次请求 */
const SEARCH_DEBOUNCE_MS = 300;

const keyword = ref('');
/** 上次生效的搜索词：用于区分「没有可用知识库」与「搜索无结果」 */
const appliedKeyword = ref('');
const loading = ref(false);
const loadError = ref('');
const items = ref<AiKnowledgeCatalogItem[]>([]);
const total = ref(0);
const pageNum = ref(1);
const selectedId = ref<null | number | string>(null);
const detail = ref<AiKnowledgeCatalogDetail | null>(null);
const documents = ref<AiKnowledgeCatalogDocument[]>([]);
const documentTotal = ref(0);
const documentPage = ref(1);
const documentsLoading = ref(false);
const documentsError = ref('');
const detailLoading = ref(false);
const detailError = ref('');
const downloadingId = ref<null | number | string>(null);
/** 引用回跳命中的文档：翻到所在页并高亮 */
const highlightDocumentId = ref<null | number | string>(null);
/** 库内问答抽屉 */
const askOpen = ref(false);
const askTarget = ref<null | { id: number | string; name: string }>(null);

/** 列表与详情各用自增序号丢弃过期响应，避免快速切换时旧结果覆盖新结果 */
let listSeq = 0;
let detailSeq = 0;
let searchTimer: ReturnType<typeof setTimeout> | undefined;

const activeItem = computed(
  () => items.value.find((item) => item.id === selectedId.value) ?? null,
);

/** 服务端逐库裁决：未授予原文读取的知识库即使有权限码也不可下载 */
const downloadReady = computed(
  () => Boolean(props.downloadDocument) && detail.value?.canRead !== false,
);

/** 提问入口三态门禁：无对话能力 / 无就绪文档 / 可用，文案互不相同 */
const askGate = computed(() => {
  if (!props.chatPlatform) {
    return { ok: false, reason: '当前端未接入 AI 对话，暂不能提问' };
  }
  if (!props.canChat) {
    return { ok: false, reason: '当前账号没有「AI 对话」权限（ai:chat:use）' };
  }
  if (!detail.value) {
    return { ok: false, reason: '知识库信息加载中' };
  }
  if (detail.value.readyDocumentCount === 0) {
    return { ok: false, reason: '暂无已就绪文档，请等待索引完成' };
  }
  // 服务端按 ReadBit 构造作用域：不可读的库直接提问只会拿到 scope_unavailable
  if (detail.value.canRead === false) {
    return { ok: false, reason: '当前知识库未授予原文读取权限，暂时无法问答' };
  }
  return { ok: true, reason: '仅检索当前知识库' };
});

/**
 * 面板专用平台：点引用先关面板，再交给平台回跳当前库文档，
 * 形成「答案 → 原文定位」闭环而不叠加两层浮层。
 */
const askPlatform = computed<AiDialogPlatform | undefined>(() => {
  const base = props.chatPlatform;
  if (!base) {
    return undefined;
  }
  return {
    ...base,
    openCitationSource: (citation) => {
      askOpen.value = false;
      base.openCitationSource?.(citation);
    },
  };
});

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
  pageSize: DOCUMENT_PAGE_SIZE,
  showSizeChanger: false,
  showQuickJumper: true,
  showTotal: (value: number) => `共 ${value} 个文档`,
  total: documentTotal.value,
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

function errorMessage(error: unknown, fallback: string) {
  return error instanceof Error && error.message ? error.message : fallback;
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

/** 目录分页：追加下一页并按 id 去重（新库插入不会造成重复项） */
async function loadMore() {
  if (loading.value || items.value.length >= total.value) {
    return;
  }
  const seq = listSeq;
  loading.value = true;
  try {
    const next = pageNum.value + 1;
    const result = await props.api.list(
      { pageNum: next, pageSize: PAGE_SIZE },
      appliedKeyword.value || null,
    );
    if (seq !== listSeq) {
      return;
    }
    const seen = new Set(items.value.map((item) => String(item.id)));
    items.value = [
      ...items.value,
      ...result.rows.filter((item) => !seen.has(String(item.id))),
    ];
    total.value = result.total;
    pageNum.value = next;
  } catch (error) {
    if (seq === listSeq) {
      loadError.value = errorMessage(error, '知识库列表加载失败');
    }
  } finally {
    if (seq === listSeq) {
      loading.value = false;
    }
  }
}

/**
 * 深链目标库不在首页时补一条占位项：
 * 目录只按更新时间分页，目标库可能排在后面的页，不能因此丢失定位。
 */
async function ensureFocusItem(seq: number) {
  const focusId = props.focusKnowledgeId;
  if (
    focusId === null ||
    focusId === undefined ||
    items.value.some((item) => sameId(item.id, focusId))
  ) {
    return;
  }
  try {
    const found = await props.api.detail(focusId);
    if (seq !== listSeq || !found) {
      return;
    }
    items.value = [
      {
        id: found.id,
        code: found.code,
        name: found.name,
        description: found.description,
        documentCount: found.documentCount,
        readyDocumentCount: found.readyDocumentCount,
        canRead: found.canRead,
        updateTime: found.updateTime,
      },
      ...items.value,
    ];
  } catch {
    // 目标库不可见（无权限/已删除）：不注入，保持列表原样
  }
}

async function load() {
  if (!props.canBrowse) {
    return;
  }
  const seq = ++listSeq;
  loading.value = true;
  loadError.value = '';
  try {
    const result = await props.api.list(
      { pageNum: 1, pageSize: PAGE_SIZE },
      keyword.value.trim() || null,
    );
    if (seq !== listSeq) {
      return;
    }
    items.value = result.rows;
    total.value = result.total;
    pageNum.value = 1;
    appliedKeyword.value = keyword.value.trim();
    await ensureFocusItem(seq);
    if (seq !== listSeq) {
      return;
    }
    // 引用回跳优先命中目标知识库，其次保留当前选中，最后回落到第一项
    const target =
      items.value.find((item) => sameId(item.id, props.focusKnowledgeId)) ??
      items.value.find((item) => sameId(item.id, selectedId.value)) ??
      items.value[0];
    if (target) {
      await select(target, true);
    } else {
      selectedId.value = null;
      resetDetail();
    }
  } catch (error) {
    if (seq !== listSeq) {
      return;
    }
    items.value = [];
    total.value = 0;
    loadError.value = errorMessage(error, '知识库列表加载失败');
    selectedId.value = null;
    resetDetail();
  } finally {
    if (seq === listSeq) {
      loading.value = false;
    }
  }
}

function resetDetail() {
  detailSeq += 1;
  detail.value = null;
  documents.value = [];
  documentTotal.value = 0;
  documentPage.value = 1;
  documentsError.value = '';
  detailError.value = '';
  detailLoading.value = false;
  documentsLoading.value = false;
  highlightDocumentId.value = null;
}

/**
 * 在文档分页里定位目标文档：首页没有就继续翻，
 * 页数上限防止目标不在此库时无界请求；未命中不高亮。
 */
async function findDocumentPage(
  knowledgeId: number | string,
  documentId: number | string,
  seq: number,
) {
  const first = await props.api.documents(knowledgeId, {
    pageNum: 1,
    pageSize: DOCUMENT_PAGE_SIZE,
  });
  if (seq !== detailSeq) {
    return { page: 1, result: first };
  }
  if (first.rows.some((item) => sameId(item.id, documentId))) {
    highlightDocumentId.value = documentId;
    return { page: 1, result: first };
  }
  const maxPage = Math.min(
    Math.ceil(first.total / DOCUMENT_PAGE_SIZE),
    FOCUS_MAX_PAGES,
  );
  for (let page = 2; page <= maxPage; page += 1) {
    const next = await props.api.documents(knowledgeId, {
      pageNum: page,
      pageSize: DOCUMENT_PAGE_SIZE,
    });
    if (seq !== detailSeq) {
      return { page: 1, result: first };
    }
    if (next.rows.some((item) => sameId(item.id, documentId))) {
      highlightDocumentId.value = documentId;
      return { page, result: next };
    }
  }
  highlightDocumentId.value = null;
  return { page: 1, result: first };
}

async function fetchDocuments(
  seq: number,
  knowledgeId: number | string,
  page: number,
) {
  const focus = props.focusDocumentId;
  const useFocus =
    page === 1 &&
    focus !== null &&
    focus !== undefined &&
    (!props.focusKnowledgeId || sameId(props.focusKnowledgeId, knowledgeId));
  const found = useFocus
    ? await findDocumentPage(knowledgeId, focus, seq)
    : {
        page,
        result: await props.api.documents(knowledgeId, {
          pageNum: page,
          pageSize: DOCUMENT_PAGE_SIZE,
        }),
      };
  if (seq !== detailSeq) {
    return;
  }
  if (!useFocus) {
    highlightDocumentId.value = null;
  }
  documents.value = found.result.rows;
  documentTotal.value = found.result.total;
  documentPage.value = found.page;
}

async function select(item: AiKnowledgeCatalogItem, force = false) {
  // 重复点击当前项不再请求（DK-07 的顺带优化）
  if (
    !force &&
    sameId(item.id, selectedId.value) &&
    detail.value &&
    !detailError.value
  ) {
    return;
  }
  selectedId.value = item.id;
  const seq = ++detailSeq;
  detailLoading.value = true;
  documentsLoading.value = true;
  detailError.value = '';
  documentsError.value = '';
  detail.value = null;
  documents.value = [];
  documentTotal.value = 0;
  documentPage.value = 1;
  highlightDocumentId.value = null;
  try {
    const nextDetail = await props.api.detail(item.id);
    if (seq !== detailSeq) {
      return;
    }
    if (!nextDetail) {
      throw new Error('知识库不可用或无权访问');
    }
    detail.value = nextDetail;
    await fetchDocuments(seq, item.id, 1);
  } catch (error) {
    if (seq !== detailSeq) {
      return;
    }
    detailError.value = errorMessage(error, '知识库详情加载失败');
  } finally {
    if (seq === detailSeq) {
      detailLoading.value = false;
      documentsLoading.value = false;
    }
  }
}

/** 翻页与重试共用的加载：只换文档页，不清空已加载的详情 */
async function loadDocumentPage(page: number) {
  const knowledgeId = selectedId.value;
  if (knowledgeId === null) {
    return;
  }
  const seq = ++detailSeq;
  documentsLoading.value = true;
  documentsError.value = '';
  try {
    await fetchDocuments(seq, knowledgeId, page);
  } catch (error) {
    if (seq === detailSeq) {
      documentsError.value = errorMessage(error, '文档列表加载失败');
    }
  } finally {
    if (seq === detailSeq) {
      documentsLoading.value = false;
    }
  }
}

async function handleTableChange(next: { current?: number }) {
  const page = next.current ?? 1;
  if (
    selectedId.value === null ||
    page === documentPage.value ||
    documentsLoading.value
  ) {
    return;
  }
  await loadDocumentPage(page);
}

/** 文档区失败重试：当前页不变，不受「同页不重复加载」判定限制 */
function retryDocuments() {
  void loadDocumentPage(documentPage.value);
}

/** 同一页面内从对话跳到另一条引用时，路由 query 变化要重新定位 */
async function applyFocusChange(nextKnowledgeId: null | number | string) {
  if (sameId(nextKnowledgeId, selectedId.value) && selectedId.value !== null) {
    // 库未变、文档变了：回到第一页并按 focusDocumentId 重新定位
    await loadDocumentPage(1);
    return;
  }
  const matched = items.value.find((item) => sameId(item.id, nextKnowledgeId));
  if (matched) {
    await select(matched, true);
  } else {
    await load();
  }
}

/** 搜索防抖：输入停顿后再发请求；清空立即重置；回车立即生效 */
function scheduleSearch() {
  if (searchTimer) {
    clearTimeout(searchTimer);
  }
  searchTimer = setTimeout(() => {
    searchTimer = undefined;
    void load();
  }, SEARCH_DEBOUNCE_MS);
}

function handleKeywordInput(value: string) {
  keyword.value = value;
  if (!value.trim()) {
    if (searchTimer) {
      clearTimeout(searchTimer);
      searchTimer = undefined;
    }
    void load();
    return;
  }
  scheduleSearch();
}

function handleSearchEnter() {
  if (searchTimer) {
    clearTimeout(searchTimer);
    searchTimer = undefined;
  }
  void load();
}

function canDownloadRow(document: AiKnowledgeCatalogDocument) {
  return (
    downloadReady.value &&
    document.status === 'Ready' &&
    document.canDownloadOriginal === true &&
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

function rowClassName(record: AiKnowledgeCatalogDocument) {
  return sameId(record.id, highlightDocumentId.value) ? 'bg-primary/5' : '';
}

/** 打开库内问答：作用域锁定当前库，不复用智能体绑定关系 */
function openAsk() {
  if (!askGate.value.ok || !detail.value) {
    return;
  }
  askTarget.value = { id: detail.value.id, name: detail.value.name };
  askOpen.value = true;
}

watch(
  () => [props.focusKnowledgeId, props.focusDocumentId],
  () => {
    void applyFocusChange(props.focusKnowledgeId ?? null);
  },
);

onMounted(load);

onBeforeUnmount(() => {
  if (searchTimer) {
    clearTimeout(searchTimer);
  }
});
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
            @press-enter="handleSearchEnter"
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

            <div v-if="items.length < total" class="mt-2 flex justify-center">
              <Button size="small" type="link" @click="loadMore">
                加载更多（{{ items.length }} / {{ total }}）
              </Button>
            </div>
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
                <Tooltip :title="askGate.reason">
                  <Button
                    :disabled="!askGate.ok"
                    size="small"
                    type="primary"
                    @click="openAsk"
                  >
                    向本库提问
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
              v-if="detailLoading && documents.length === 0"
              class="flex min-h-[280px] items-center justify-center"
            >
              <Spin />
            </div>
            <template v-else>
              <div v-if="documentsError" class="mb-2">
                <Empty
                  :description="documentsError"
                  :image="Empty.PRESENTED_IMAGE_SIMPLE"
                >
                  <Button size="small" @click="retryDocuments">重试</Button>
                </Empty>
              </div>
              <Table
                v-else-if="documents.length > 0 || documentsLoading"
                :columns="columns"
                :data-source="documents"
                :loading="documentsLoading"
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
                      v-if="
                        canDownloadRow(record as AiKnowledgeCatalogDocument)
                      "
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
              <div
                v-else
                class="flex min-h-[280px] items-center justify-center"
              >
                <Empty
                  description="该知识库还没有可用文档，文档完成解析与向量化后会出现在这里"
                  :image="Empty.PRESENTED_IMAGE_SIMPLE"
                />
              </div>
            </template>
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

    <Drawer
      v-if="askTarget"
      :open="askOpen"
      :size="900"
      destroy-on-close
      placement="right"
      :title="`向「${askTarget.name}」提问`"
      @close="askOpen = false"
    >
      <div class="h-[calc(100vh_-_140px)] min-h-0">
        <AiDialog
          v-if="askPlatform"
          :key="String(askTarget.id)"
          embedded
          :knowledge-base-id="askTarget.id"
          :platform="askPlatform"
          :scope-name="askTarget.name"
          :show-session-sidebar="false"
        />
      </div>
    </Drawer>
  </div>
</template>
