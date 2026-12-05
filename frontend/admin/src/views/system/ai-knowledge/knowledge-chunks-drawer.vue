<script setup lang="ts">
import type {
  AiKnowledgeChunk,
  AiKnowledgeDocument,
} from '@/api/ai/knowledge/model';
import type { ID } from '@/api/common';

import { computed, ref, watch } from 'vue';

import { aiKnowledgeChunks } from '@/api/ai/knowledge';
import { useI18n } from '@mud/ui/locales';
import {
  Alert,
  Button,
  Drawer,
  Empty,
  Input,
  Spin,
  Table,
  Tag,
  Tooltip,
} from 'antdv-next';

const props = defineProps<{
  document?: AiKnowledgeDocument | null;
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

const columns = computed(() => [
  {
    title: t('pages.common.serial'),
    dataIndex: 'chunkNo',
    key: 'chunkNo',
    width: 70,
  },
  { title: t('pages.system.aiKnowledge.columnContent'), key: 'content' },
  {
    title: t('pages.system.aiKnowledge.columnPosition'),
    key: 'position',
    width: 130,
  },
  {
    title: t('pages.system.aiKnowledge.columnToken'),
    dataIndex: 'tokenCount',
    key: 'tokenCount',
    width: 80,
  },
  {
    title: t('pages.system.aiKnowledge.columnVector'),
    key: 'vector',
    width: 90,
  },
]);

async function load() {
  if (!props.document) {
    rows.value = [];
    total.value = 0;
    return;
  }
  loading.value = true;
  try {
    const result = await aiKnowledgeChunks(
      props.knowledgeId,
      props.document.id,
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
        : t('pages.system.aiKnowledge.chunksLoadFailed');
  } finally {
    loading.value = false;
  }
}

function handleSearch() {
  pageNum.value = 1;
  void load();
}

function handleReset() {
  keyword.value = '';
  pageNum.value = 1;
  void load();
}

watch(
  [() => props.open, () => props.document?.id],
  ([open]) => {
    if (!open) {
      rows.value = [];
      total.value = 0;
      keyword.value = '';
      pageNum.value = 1;
      pageSize.value = PAGE_SIZE;
      error.value = '';
      return;
    }
    void load();
  },
  { immediate: true },
);
</script>

<template>
  <Drawer
    :open="open"
    :title="
      $t('pages.system.aiKnowledge.chunksTitle', {
        name: document?.fileName ?? '',
      })
    "
    :size="900"
    @close="emit('update:open', false)"
  >
    <Alert
      class="mb-3"
      :message="$t('pages.system.aiKnowledge.chunksAlert')"
      type="info"
      show-icon
    />
    <div class="mb-3 flex items-center gap-2">
      <Input
        v-model:value="keyword"
        allow-clear
        class="max-w-xs"
        :placeholder="$t('pages.system.aiKnowledge.chunksFilterPlaceholder')"
        @press-enter="handleSearch"
      />
      <Button type="primary" @click="handleSearch">
        {{ $t('pages.system.aiKnowledge.query') }}
      </Button>
      <Button @click="handleReset">{{ $t('pages.common.reset') }}</Button>
    </div>
    <Alert v-if="error" class="mb-3" :message="error" type="error" show-icon />
    <Spin :spinning="loading">
      <Table
        v-if="rows.length > 0 || loading"
        :columns="columns"
        :data-source="rows"
        :pagination="{
          current: pageNum,
          pageSize,
          showSizeChanger: true,
          showTotal: (value: number) =>
            t('pages.system.aiKnowledge.totalChunks', { count: value }),
          total,
        }"
        row-key="id"
        size="small"
        @change="
          (pagination) => {
            pageNum = pagination.current ?? 1;
            pageSize = pagination.pageSize ?? PAGE_SIZE;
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
                {{ $t('pages.system.aiKnowledge.prefixLabel')
                }}{{ record.prefixText }}
              </div>
              <div class="text-xs whitespace-pre-wrap">
                {{ record.content.slice(record.prefixText.length) }}
              </div>
              <div
                v-if="record.heading || record.page"
                class="text-muted-foreground flex flex-wrap gap-x-3 text-xs"
              >
                <span v-if="record.heading">
                  {{ $t('pages.system.aiKnowledge.headingLabel')
                  }}{{ record.heading }}
                </span>
                <span v-if="record.page">
                  {{
                    $t('pages.system.aiKnowledge.pageLabel', {
                      page: record.page,
                    })
                  }}
                </span>
              </div>
              <Tooltip
                v-if="record.parentContent"
                :title="record.parentContent"
              >
                <div class="text-muted-foreground truncate text-xs">
                  {{ $t('pages.system.aiKnowledge.parentLabel')
                  }}{{ record.parentContent }}
                </div>
              </Tooltip>
            </div>
          </template>
          <template v-else-if="column.key === 'position'">
            <span class="text-xs">
              {{ record.startPosition }}–{{ record.endPosition }}
            </span>
            <div class="text-muted-foreground text-xs">
              {{
                $t('pages.system.aiKnowledge.generationLabel', {
                  generation: record.indexGeneration,
                })
              }}
            </div>
          </template>
          <template v-else-if="column.key === 'vector'">
            <Tag v-if="record.hasVector" color="green">
              {{ $t('pages.system.aiKnowledge.vectorized') }}
            </Tag>
            <Tag v-else color="red">
              {{ $t('pages.system.aiKnowledge.vectorMissing') }}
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
      <Empty v-else :description="$t('pages.system.aiKnowledge.noChunks')" />
    </Spin>
  </Drawer>
</template>
