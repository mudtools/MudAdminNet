<script setup lang="ts">
import type { AiKnowledgeChunk } from '@/api/ai/knowledge/model';
import type { ID } from '@/api/common';

import type { SourceChunkFocus } from './source-viewer-modal.vue';

import { computed, ref, watch } from 'vue';

import { aiKnowledgeChunks } from '@/api/ai/knowledge';
import { useI18n } from '@mud/ui/locales';
import {
  Alert,
  Button,
  Drawer,
  Empty,
  Input,
  Table,
  Tag,
  Tooltip,
} from 'antdv-next';

import SourceViewerModal from './source-viewer-modal.vue';

const props = defineProps<{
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
  knowledgeId: ID;
  open: boolean;
}>();
const emit = defineEmits<{ 'update:open': [value: boolean] }>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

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
/** 原文视图：当前查看的分段行与开关 */
const sourceOpen = ref(false);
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

async function load() {
  if (!props.documentId) {
    rows.value = [];
    total.value = 0;
    return;
  }
  loading.value = true;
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
    rows.value = result.rows;
    total.value = result.total;
    error.value = '';
  } catch (caught) {
    error.value =
      caught instanceof Error
        ? caught.message
        : t('pages.ai.knowledge.chunksLoadFailed');
  } finally {
    loading.value = false;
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
  loading.value = true;
  try {
    const located = await aiKnowledgeChunks(
      props.knowledgeId,
      props.documentId,
      { chunkId: focusId, pageNum: 1, pageSize: 1 },
    );
    const target = located.rows[0];
    if (!target) {
      await load();
      return;
    }
    keyword.value = '';
    pageNum.value = Math.max(1, Math.ceil(target.chunkNo / pageSize.value));
    await load();
    if (!rows.value.some((row) => String(row.id) === String(focusId))) {
      rows.value = [target];
      total.value = 1;
    }
    highlightId.value = focusId;
    error.value = '';
  } catch (caught) {
    error.value =
      caught instanceof Error
        ? caught.message
        : t('pages.ai.knowledge.chunksLoadFailed');
    await load();
  } finally {
    loading.value = false;
  }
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

/** 打开原文视图并按绝对字符区间 + 页码定位（PRD-20 F5.2） */
function openSource(record: AiKnowledgeChunk) {
  sourceFocus.value = {
    endPosition: record.endPosition,
    left: record.left,
    page: record.page,
    startPosition: record.startPosition,
    top: record.top,
  };
  sourceOpen.value = true;
}

function rowClassName(record: AiKnowledgeChunk) {
  return String(record.id) === String(highlightId.value)
    ? 'bg-amber-50 dark:bg-amber-500/15'
    : '';
}

watch(
  [() => props.open, () => props.documentId, () => props.focusChunkId],
  ([open]) => {
    if (!open) {
      rows.value = [];
      total.value = 0;
      keyword.value = '';
      pageNum.value = 1;
      pageSize.value = PAGE_SIZE;
      error.value = '';
      highlightId.value = null;
      sourceOpen.value = false;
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
    :title="title"
    :size="900"
    @close="emit('update:open', false)"
  >
    <div class="flex h-full min-h-0 flex-col gap-3">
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
                <!-- BUG-01：纯图形/空表区域没有正文，语义只来自视觉描述；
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

    <SourceViewerModal
      v-model:open="sourceOpen"
      :document-id="documentId"
      :file-name="fileName"
      :focus="sourceFocus"
      :knowledge-id="knowledgeId"
    />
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
