<script setup lang="ts">
import type { AiKnowledgeChunk } from '@/api/ai/knowledge/model';
import type { ID } from '@/api/common';
import type { SourceChunkFocus } from '@mud/ai/views';

import { computed, ref, watch } from 'vue';

import { aiKnowledgeChunks, aiKnowledgeDownload } from '@/api/ai/knowledge';
import { downloadFileFromBlob } from '@/utils/download';
import {
  DownloadOutlined,
  FileTextOutlined,
  ProfileOutlined,
} from '@antdv-next/icons';
import { CitationSourceContent } from '@mud/ai/views';
import { useMudI18n } from '@mud/ui/locales';
import {
  Alert,
  Button,
  Drawer,
  Empty,
  Input,
  message,
  Segmented,
  Table,
  Tag,
  Tooltip,
} from 'antdv-next';

const props = defineProps<{
  /** 原文下载入口（缺省隐藏，与原文浏览独立） */
  canDownloadOriginal?: boolean;
  /**
   * 原文视图与内容端点同口径（Ready + 读权限 + 源文档下载权），缺省不展示原文入口。
   * 不在这里重复判权限码：调用方按行级能力位与库启用状态求值后传入。
   */
  canViewOriginal?: boolean;
  /**
   * 目标文档 id；为空表示无目标（不请求）。
   * 只接受 id + 文件名：调用方（文档列表分页 / 召回结果）无需持有完整文档对象，
   * 也就不再受"当前页是否包含该文档"影响。
   */
  documentId?: ID | null;
  /** 仅用于标题展示 */
  fileName?: string;
  /** 引用定位目标分段 id；非空时打开即定位并高亮该分段 */
  focusChunkId?: ID | null;
  /** chunkId 未命中时的搜索词回退（取引用片段文本），仅展示性定位不强行高亮 */
  focusKeyword?: string;
  knowledgeId: ID;
  open: boolean;
}>();
const emit = defineEmits<{ 'update:open': [value: boolean] }>();

const { t } = useMudI18n();

const PAGE_SIZE = 20;
const loading = ref(false);
const error = ref('');
const rows = ref<AiKnowledgeChunk[]>([]);
const total = ref(0);
const pageNum = ref(1);
const pageSize = ref(PAGE_SIZE);
const keyword = ref('');
/** 高亮的目标分段 id；null 表示普通浏览 */
const highlightId = ref<ID | null>(null);
/** 抽屉内视图：分段 / 原文；原文按需挂载，切回分段保留已加载状态 */
type DrawerView = 'chunks' | 'original';
const viewMode = ref<DrawerView>('chunks');
const originalMounted = ref(false);
const viewOptions = computed(() => [
  { label: t('pages.ai.knowledge.viewTabChunks'), value: 'chunks' },
  { label: t('pages.ai.knowledge.viewTabOriginal'), value: 'original' },
]);
/** 原文定位信息：点击分段「查看原文」时带入，null 表示整篇浏览 */
const sourceFocus = ref<null | SourceChunkFocus>(null);

/** 引用来自对话时可能拿不到文件名，此时用不带文档名的标题，避免出现悬空的分隔符 */
const title = computed(() =>
  props.fileName
    ? t('pages.ai.knowledge.chunksTitle', { name: props.fileName })
    : t('pages.ai.knowledge.chunksTitlePlain'),
);

const columns = computed(() => [
  {
    title: t('pages.common.serial'),
    dataIndex: 'chunkNo',
    key: 'chunkNo',
    width: 70,
  },
  { title: t('pages.ai.knowledge.columnContent'), key: 'content' },
  {
    title: t('pages.ai.knowledge.columnPosition'),
    key: 'position',
    width: 130,
  },
  {
    title: t('pages.ai.knowledge.columnToken'),
    dataIndex: 'tokenCount',
    key: 'tokenCount',
    width: 80,
  },
  {
    title: t('pages.ai.knowledge.columnVector'),
    key: 'vector',
    width: 90,
  },
]);

/** 请求令牌：搜索/翻页/定位/关闭时只接受最新一次响应，过期响应直接丢弃 */
let requestSeq = 0;

async function runLoad(token: number): Promise<boolean> {
  if (!props.documentId) {
    rows.value = [];
    total.value = 0;
    return false;
  }
  try {
    const result = await aiKnowledgeChunks(
      props.knowledgeId,
      props.documentId,
      {
        pageNum: pageNum.value,
        pageSize: pageSize.value,
        keyword: keyword.value.trim() || undefined,
      },
    );
    if (token !== requestSeq || !props.open) {
      return false;
    }
    rows.value = result.rows;
    total.value = result.total;
    error.value = '';
    return true;
  } catch (caught) {
    if (token !== requestSeq || !props.open) {
      return false;
    }
    error.value =
      caught instanceof Error
        ? caught.message
        : t('pages.ai.knowledge.chunksLoadFailed');
    return false;
  }
}

async function load() {
  const token = ++requestSeq;
  loading.value = true;
  try {
    await runLoad(token);
  } finally {
    if (token === requestSeq) {
      loading.value = false;
    }
  }
}

/**
 * 引用定位：先用 chunkId 精确取目标分段拿到 chunkNo，据此估算所在页并加载上下文；
 * 若页码估算未命中（chunkNo 非连续等），兜底只展示该目标段。最后高亮目标行。
 */
async function locate(focusId: ID) {
  if (!props.documentId) {
    return;
  }
  const token = ++requestSeq;
  loading.value = true;
  try {
    const located = await aiKnowledgeChunks(
      props.knowledgeId,
      props.documentId,
      { chunkId: focusId, pageNum: 1, pageSize: 1 },
    );
    if (token !== requestSeq || !props.open) {
      return;
    }
    const target = located.rows[0];
    if (!target) {
      await fallbackLocate(token);
      return;
    }
    keyword.value = '';
    pageNum.value = Math.max(1, Math.ceil(target.chunkNo / pageSize.value));
    await runLoad(token);
    if (token !== requestSeq || !props.open) {
      return;
    }
    if (!rows.value.some((row) => String(row.id) === String(focusId))) {
      rows.value = [target];
      total.value = 1;
    }
    highlightId.value = focusId;
    error.value = '';
  } catch (caught) {
    if (token !== requestSeq || !props.open) {
      return;
    }
    error.value =
      caught instanceof Error
        ? caught.message
        : t('pages.ai.knowledge.chunksLoadFailed');
    await runLoad(token);
  } finally {
    if (token === requestSeq) {
      loading.value = false;
    }
  }
}

/** chunkId 已失效时按引用片段关键词回退搜索；仍无结果则回到全量列表并轻提示 */
async function fallbackLocate(token: number) {
  const fallback = props.focusKeyword?.trim();
  if (!fallback || !props.documentId) {
    await runLoad(token);
    return;
  }
  keyword.value = fallback;
  pageNum.value = 1;
  highlightId.value = null;
  await runLoad(token);
  if (token !== requestSeq || !props.open) {
    return;
  }
  if (rows.value.length > 0) {
    message.info(t('pages.ai.knowledge.locateFallbackHint'));
    return;
  }
  message.info(t('pages.ai.knowledge.locateMissing'));
}

function handleSearch() {
  pageNum.value = 1;
  highlightId.value = null;
  void load();
}

function handleReset() {
  keyword.value = '';
  pageNum.value = 1;
  highlightId.value = null;
  void load();
}

/** 清除定位、回到普通全量浏览 */
function clearLocate() {
  highlightId.value = null;
  pageNum.value = 1;
  void load();
}

/** 定位原文：切到原文视图并按绝对字符区间 + 页码定位（复用共享原文内容区） */
function openSource(record: AiKnowledgeChunk) {
  if (!props.canViewOriginal) {
    return;
  }
  sourceFocus.value = {
    endPosition: record.endPosition,
    left: record.left,
    page: record.page,
    startPosition: record.startPosition,
    top: record.top,
  };
  viewMode.value = 'original';
}

/** 原文视图按需读取字节：未打开原文页签前不发起内容请求 */
function loadOriginalBlob(): Promise<Blob> {
  if (!props.documentId) {
    return Promise.reject(new Error('documentId is required'));
  }
  return aiKnowledgeDownload(props.knowledgeId, props.documentId);
}

const downloadingOriginal = ref(false);

async function downloadOriginal(): Promise<void> {
  if (!props.documentId || downloadingOriginal.value) {
    return;
  }
  downloadingOriginal.value = true;
  try {
    const blob = await aiKnowledgeDownload(props.knowledgeId, props.documentId);
    downloadFileFromBlob({
      fileName: props.fileName ?? '',
      source: blob,
    });
  } catch (caught) {
    message.error(
      caught instanceof Error
        ? caught.message
        : t('pages.ai.knowledge.downloadFailed'),
    );
  } finally {
    downloadingOriginal.value = false;
  }
}

function rowClassName(record: AiKnowledgeChunk) {
  return String(record.id) === String(highlightId.value)
    ? 'bg-amber-50 dark:bg-amber-500/15'
    : '';
}

watch(viewMode, (mode) => {
  if (mode === 'original') {
    originalMounted.value = true;
  }
});

watch(
  [() => props.open, () => props.documentId, () => props.focusChunkId],
  ([open]) => {
    if (!open) {
      requestSeq += 1;
      loading.value = false;
      rows.value = [];
      total.value = 0;
      keyword.value = '';
      pageNum.value = 1;
      pageSize.value = PAGE_SIZE;
      error.value = '';
      highlightId.value = null;
      viewMode.value = 'chunks';
      originalMounted.value = false;
      sourceFocus.value = null;
      return;
    }
    if (props.focusChunkId) {
      void locate(props.focusChunkId);
    } else {
      void load();
    }
  },
  { immediate: true },
);
</script>

<template>
  <Drawer
    :open="open"
    :size="900"
    :styles="{
      body: {
        display: 'flex',
        flexDirection: 'column',
        minHeight: 0,
        overflow: 'hidden',
      },
    }"
    @close="emit('update:open', false)"
  >
    <template #title>
      <div class="flex min-w-0 items-center gap-2">
        <span class="truncate" :title="title">{{ title }}</span>
        <Button
          v-if="viewMode === 'original' && canDownloadOriginal"
          class="shrink-0"
          :loading="downloadingOriginal"
          size="small"
          @click="downloadOriginal"
        >
          <template #icon><DownloadOutlined /></template>
          {{ $t('pages.common.download') }}
        </Button>
      </div>
    </template>
    <template #extra>
      <Segmented
        v-if="canViewOriginal"
        v-model:value="viewMode"
        :options="viewOptions"
      >
        <template #iconRender="{ value }">
          <ProfileOutlined v-if="value === 'chunks'" />
          <FileTextOutlined v-else />
        </template>
      </Segmented>
    </template>

    <div class="flex min-h-0 flex-1 flex-col">
      <div
        v-show="viewMode === 'chunks'"
        class="flex min-h-0 flex-1 flex-col gap-3"
      >
        <Alert
          class="shrink-0"
          :message="$t('pages.ai.knowledge.chunksAlert')"
          type="info"
          show-icon
        />
        <div
          v-if="highlightId"
          class="flex shrink-0 items-center justify-between gap-2 rounded-lg bg-emerald-50 px-3 py-2 text-xs text-emerald-700 dark:bg-emerald-500/15 dark:text-emerald-300"
        >
          <span>{{ $t('pages.ai.knowledge.locateChunkHint') }}</span>
          <Button size="small" type="link" @click="clearLocate">
            {{ $t('pages.ai.knowledge.clearLocate') }}
          </Button>
        </div>
        <div class="flex shrink-0 items-center gap-2">
          <Input
            v-model:value="keyword"
            allow-clear
            class="max-w-xs"
            :placeholder="$t('pages.ai.knowledge.chunksFilterPlaceholder')"
            @press-enter="handleSearch"
          />
          <Button type="primary" @click="handleSearch">
            {{ $t('pages.ai.knowledge.query') }}
          </Button>
          <Button @click="handleReset">{{ $t('pages.common.reset') }}</Button>
        </div>
        <Alert
          v-if="error"
          class="shrink-0"
          :message="error"
          type="error"
          show-icon
        />
        <div class="chunks-table-region flex min-h-0 flex-1 flex-col">
          <Table
            v-if="rows.length > 0 || loading"
            :columns="columns"
            :data-source="rows"
            :loading="loading"
            :pagination="{
              current: pageNum,
              pageSize,
              showSizeChanger: true,
              showQuickJumper: true,
              showTotal: (value: number) =>
                t('pages.ai.knowledge.totalChunks', { count: value }),
              total,
            }"
            :row-class-name="rowClassName"
            :scroll="{ y: '100%' }"
            row-key="id"
            size="small"
            @change="
              (pagination) => {
                pageNum = pagination.current ?? 1;
                pageSize = pagination.pageSize ?? PAGE_SIZE;
                highlightId = null;
                load();
              }
            "
          >
            <template #bodyCell="{ column, record }">
              <template v-if="column.key === 'content'">
                <div class="space-y-1">
                  <div
                    v-if="record.prefixText"
                    class="bg-muted/60 text-muted-foreground rounded px-2 py-1 text-xs whitespace-pre-wrap"
                  >
                    {{ $t('pages.ai.knowledge.prefixLabel')
                    }}{{ record.prefixText }}
                  </div>
                  <div class="text-xs whitespace-pre-wrap">
                    {{ record.content.slice((record.prefixText ?? '').length) }}
                  </div>
                  <!--  ：纯图形/空表区域没有正文，语义只来自视觉描述；
                     独立斜体样式 + 明示标签，避免被误读为原文（PRD-25 §4.1.4） -->
                  <div
                    v-if="record.semanticDescription"
                    class="text-muted-foreground rounded bg-blue-50/70 px-2 py-1 text-xs leading-5 whitespace-pre-wrap italic dark:bg-blue-500/15"
                  >
                    <span class="font-medium not-italic"
                      >{{
                        $t('pages.ai.knowledge.semanticDescriptionLabel')
                      }}：</span
                    >
                    {{ record.semanticDescription }}
                  </div>
                  <div
                    v-else-if="!record.content"
                    class="text-muted-foreground text-xs italic"
                  >
                    {{ $t('pages.ai.knowledge.noContentPlaceholder') }}
                  </div>
                  <div
                    v-if="record.heading || record.page"
                    class="text-muted-foreground flex flex-wrap gap-x-3 text-xs"
                  >
                    <span v-if="record.heading">
                      {{ $t('pages.ai.knowledge.headingLabel')
                      }}{{ record.heading }}
                    </span>
                    <span v-if="record.page">
                      {{
                        $t('pages.ai.knowledge.pageLabel', {
                          page: record.page,
                        })
                      }}
                    </span>
                  </div>
                  <Tooltip v-if="record.parentKey" :title="record.parentKey">
                    <div class="text-muted-foreground truncate text-xs">
                      {{ $t('pages.ai.knowledge.parentLabel')
                      }}{{ record.parentKey }}
                    </div>
                  </Tooltip>
                  <Button
                    v-if="canViewOriginal"
                    class="mt-1! px-0!"
                    size="small"
                    type="link"
                    @click.stop="openSource(record)"
                  >
                    {{ $t('pages.ai.knowledge.viewSource') }}
                  </Button>
                </div>
              </template>
              <template v-else-if="column.key === 'position'">
                <span class="text-xs">
                  {{ record.startPosition }}–{{ record.endPosition }}
                </span>
                <div class="text-muted-foreground text-xs">
                  {{
                    $t('pages.ai.knowledge.generationLabel', {
                      generation: record.indexGeneration,
                    })
                  }}
                </div>
              </template>
              <template v-else-if="column.key === 'vector'">
                <Tag v-if="record.hasVector" color="green">
                  {{ $t('pages.ai.knowledge.vectorized') }}
                </Tag>
                <Tag v-else color="red">
                  {{ $t('pages.ai.knowledge.vectorMissing') }}
                </Tag>
                <div
                  v-if="record.vectorTargetId"
                  class="text-muted-foreground text-xs"
                >
                  #{{ record.vectorTargetId }}
                </div>
              </template>
            </template>
          </Table>
          <div v-else class="flex min-h-0 flex-1 items-center justify-center">
            <Empty
              :description="
                keyword.trim()
                  ? $t('pages.ai.knowledge.noChunksMatch')
                  : $t('pages.ai.knowledge.noChunks')
              "
            />
          </div>
        </div>
      </div>

      <div
        v-if="originalMounted"
        v-show="viewMode === 'original'"
        class="flex min-h-0 flex-1 flex-col"
      >
        <CitationSourceContent
          :file-name="fileName ?? ''"
          :focus="sourceFocus"
          :load-blob="loadOriginalBlob"
          :reset-key="`${knowledgeId}:${documentId ?? ''}`"
        />
      </div>
    </div>
  </Drawer>
</template>

<style scoped>
/*
 * 表格自适应抽屉高度：scroll.y 只是表体 max-height，行数少时表格会缩到内容高度，
 * 分页被推到可视区外。这里改为纵向 flex，由表体吃掉剩余空间，实现
 * 「表头固定 + 表体滚动 + 分页贴底」。
 */
.chunks-table-region :deep(.ant-table-wrapper) {
  display: flex;
  flex-direction: column;
  height: 100%;
}

.chunks-table-region :deep(.ant-spin),
.chunks-table-region :deep(.ant-spin-container),
.chunks-table-region :deep(.ant-table),
.chunks-table-region :deep(.ant-table-container) {
  display: flex;
  flex: 1;
  flex-direction: column;
  min-height: 0;
}

.chunks-table-region :deep(.ant-table-header),
.chunks-table-region :deep(.ant-table-pagination) {
  flex: none;
}

.chunks-table-region :deep(.ant-table-body) {
  flex: 1;
  min-height: 0;
}
</style>
