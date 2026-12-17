<script setup lang="ts">
import type {
  AiKnowledgeOcrMode,
  AiKnowledgeOpsDocument,
} from '@/api/ai/knowledge/model';
import type { MenuProps } from 'antdv-next';

import { computed, h } from 'vue';

import { dictLabel, getDictOptions } from '@/utils/dict';
import {
  DeleteOutlined,
  ExportOutlined,
  MoreOutlined,
  StopOutlined,
  SyncOutlined,
  ThunderboltOutlined,
} from '@antdv-next/icons';
import { DictEnum, formatDateTime } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import { Button, Dropdown, Empty, Table, Tag, Tooltip } from 'antdv-next';

import { documentStageOf, isReprocessableStatus } from '../../utils/helpers';

const props = defineProps<{
  hasRemoveAccess: boolean;
  hasReprocessAccess: boolean;
  /** 加载态交给 Table 内置遮罩，便于表体 flex 铺满、分页贴底。 */
  loading: boolean;
  /** 无任何知识库时展示引导文案，区别于「有库但无数据」。 */
  noKnowledge: boolean;
  /** 分页状态由页面持有，切换时抛给页面重新拉取。 */
  pager: { pageNum: number; pageSize: number; total: number };
  /** 当前页文档行。 */
  rows: AiKnowledgeOpsDocument[];
  /** 跨库批量操作依赖页面级选中态。 */
  selectedRowKeys: string[];
}>();

const emit = defineEmits<{
  cancel: [row: AiKnowledgeOpsDocument];
  change: [pagination: { current?: number; pageSize?: number }];
  openWorkspace: [row: AiKnowledgeOpsDocument];
  remove: [row: AiKnowledgeOpsDocument];
  reprocess: [row: AiKnowledgeOpsDocument, mode?: AiKnowledgeOcrMode];
  selectionChange: [keys: (number | string)[]];
}>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

/** 解析档位标签：缺省（Default / 未指定）按库级默认 Enhanced 展示，与单库工作台口径一致 */
const ocrModeOptions = getDictOptions(DictEnum.AI_KNOWLEDGE_OCR_MODE);
const ocrFailureKindOptions = getDictOptions(
  DictEnum.AI_KNOWLEDGE_OCR_FAILURE_KIND,
);

const columns = computed(() => [
  {
    dataIndex: 'knowledgeName',
    key: 'knowledgeName',
    title: t('pages.ai.knowledge.columnKnowledge'),
    width: 140,
    ellipsis: true,
  },
  {
    dataIndex: 'fileName',
    key: 'fileName',
    title: t('pages.ai.knowledge.columnFile'),
    ellipsis: true,
  },
  {
    key: 'stage',
    title: t('pages.ai.knowledge.columnStage'),
    width: 150,
  },
  {
    key: 'ocr',
    title: t('pages.ai.knowledge.defaultOcrModeLabel'),
    width: 130,
  },
  {
    key: 'failure',
    title: t('pages.ai.knowledge.columnFailureReason'),
    width: 200,
    ellipsis: true,
  },
  {
    dataIndex: 'updateTime',
    key: 'updateTime',
    title: t('pages.ai.knowledge.updateTime'),
    width: 170,
  },
  {
    key: 'operations',
    title: t('pages.ai.knowledge.columnOperations'),
    width: 180,
    fixed: 'right' as const,
  },
]);

function stageOf(row: AiKnowledgeOpsDocument) {
  return documentStageOf(row.status, row.vectorSyncStatus);
}

function failureReason(row: AiKnowledgeOpsDocument): null | string {
  return row.lastError || row.vectorSyncError || null;
}

/** 解析档位展示名：缺省（Default / 未指定）回落到库级默认 Enhanced */
function ocrModeLabel(mode?: null | string): string {
  const value = !mode || mode === 'Default' ? 'Enhanced' : mode;
  return dictLabel(ocrModeOptions, value);
}

function unreadablePages(row: AiKnowledgeOpsDocument): number {
  if (!row.unreadablePages) {
    return 0;
  }
  return row.unreadablePages.split(',').filter(Boolean).length;
}

function canCancel(row: AiKnowledgeOpsDocument): boolean {
  return (
    props.hasReprocessAccess && row.canReprocess && row.status === 'Processing'
  );
}

/** 与单库列表一致：处理中/待处理交给后台，不重复提交 */
function canReprocess(row: AiKnowledgeOpsDocument): boolean {
  return (
    props.hasReprocessAccess &&
    row.canReprocess &&
    isReprocessableStatus(row.status)
  );
}

function canRemove(row: AiKnowledgeOpsDocument): boolean {
  return props.hasRemoveAccess && row.canRemove;
}

/**
 * 行内次级操作收进「更多」下拉：常驻列只保留「打开工作台」，
 * 否则多个文字按钮会把文件列挤窄；重跑档位与工作台页保持一致。
 */
function actionItems(
  row: AiKnowledgeOpsDocument,
): NonNullable<MenuProps['items']> {
  const items: NonNullable<MenuProps['items']> = [];
  if (canReprocess(row)) {
    items.push({
      icon: h(SyncOutlined),
      key: 'reprocess',
      label: t('pages.ai.knowledge.reprocessAction'),
    });
    items.push({
      icon: h(ThunderboltOutlined),
      key: 'basicReprocess',
      label: t('pages.ai.knowledge.basicReprocessAction'),
    });
    items.push({
      icon: h(ThunderboltOutlined),
      key: 'enhancedReprocess',
      label: t('pages.ai.knowledge.enhancedReprocessAction'),
    });
    items.push({
      icon: h(ThunderboltOutlined),
      key: 'visionReprocess',
      label: t('pages.ai.knowledge.visionReprocessAction'),
    });
  }
  items.push({
    disabled: !canCancel(row),
    icon: h(StopOutlined),
    key: 'cancel',
    label: t('pages.ai.knowledge.cancelIndexAction'),
  });
  items.push({
    danger: true,
    disabled: !canRemove(row),
    icon: h(DeleteOutlined),
    key: 'remove',
    label: t('pages.common.delete'),
  });
  return items;
}

/** 下拉动作分发：确认等副作用由父级处理，这里只转换成对应事件。 */
function handleRowAction(key: string, row: AiKnowledgeOpsDocument) {
  switch (key) {
    case 'basicReprocess':
      emit('reprocess', row, 'Basic');
      break;
    case 'cancel':
      emit('cancel', row);
      break;
    case 'enhancedReprocess':
      emit('reprocess', row, 'Enhanced');
      break;
    case 'remove':
      emit('remove', row);
      break;
    case 'reprocess':
      emit('reprocess', row);
      break;
    case 'visionReprocess':
      emit('reprocess', row, 'Vision');
      break;
  }
}
</script>

<template>
  <div class="document-table-region flex min-h-0 flex-1 flex-col">
    <Table
      :columns="columns"
      :data-source="rows"
      :loading="loading"
      :pagination="{
        current: pager.pageNum,
        pageSize: pager.pageSize,
        total: pager.total,
        showSizeChanger: true,
      }"
      :row-selection="{
        selectedRowKeys,
        onChange: (keys: (number | string)[]) => emit('selectionChange', keys),
      }"
      row-key="id"
      size="small"
      :scroll="{ x: 1200, y: '100%' }"
      @change="emit('change', $event)"
    >
      <template #bodyCell="{ column, record }">
        <template v-if="column.key === 'knowledgeName'">
          <span class="block truncate">{{ record.knowledgeName }}</span>
        </template>
        <template v-else-if="column.key === 'fileName'">
          <div class="flex flex-col">
            <span class="truncate">{{ record.fileName }}</span>
            <span class="text-muted-foreground font-mono text-xs">
              {{ record.code }}
            </span>
          </div>
        </template>
        <template v-else-if="column.key === 'stage'">
          <div class="flex flex-col gap-1">
            <Tag :color="stageOf(record).color">
              {{ $t(`pages.ai.knowledge.${stageOf(record).key}`) }}
            </Tag>
            <span
              v-if="
                record.status === 'Processing' ||
                record.vectorSyncStatus === 'Syncing'
              "
              class="text-muted-foreground text-xs"
            >
              {{
                $t('pages.ai.knowledge.stageProgressTip', {
                  percent: record.indexProgress,
                })
              }}
            </span>
          </div>
        </template>
        <template v-else-if="column.key === 'ocr'">
          <div class="flex flex-col gap-1">
            <span>{{ ocrModeLabel(record.ocrMode) }}</span>
            <Tooltip v-if="unreadablePages(record) > 0">
              <template #title>{{ record.unreadablePages }}</template>
              <Tag color="orange">
                {{
                  $t('pages.ai.knowledge.opsUnreadableShort', {
                    count: unreadablePages(record),
                  })
                }}
              </Tag>
            </Tooltip>
          </div>
        </template>
        <template v-else-if="column.key === 'failure'">
          <div v-if="record.ocrFailureKind" class="mb-1">
            <Tag color="red">
              {{ dictLabel(ocrFailureKindOptions, record.ocrFailureKind) }}
            </Tag>
          </div>
          <Tooltip v-if="failureReason(record)">
            <template #title>{{ failureReason(record) }}</template>
            <span class="block truncate text-xs">
              {{ failureReason(record) }}
            </span>
          </Tooltip>
          <span
            v-if="!failureReason(record) && !record.ocrFailureKind"
            class="text-muted-foreground"
          >
            —
          </span>
        </template>
        <template v-else-if="column.key === 'updateTime'">
          <span>{{
            formatDateTime(record.updateTime ?? undefined) || '—'
          }}</span>
        </template>
        <template v-else-if="column.key === 'operations'">
          <div class="flex items-center gap-1">
            <Button
              size="small"
              type="link"
              :icon="h(ExportOutlined)"
              @click="emit('openWorkspace', record)"
            >
              {{ $t('pages.ai.knowledge.opsOpenWorkspace') }}
            </Button>
            <Dropdown
              v-if="actionItems(record).length > 0"
              :menu="{
                items: actionItems(record),
                onClick: (info: { key: number | string }) =>
                  handleRowAction(String(info.key), record),
              }"
              :trigger="['click']"
            >
              <Button :icon="h(MoreOutlined)" size="small" type="link">
                {{ $t('pages.common.more') }}
              </Button>
            </Dropdown>
          </div>
        </template>
      </template>
      <template #emptyText>
        <Empty
          :description="
            noKnowledge
              ? $t('pages.ai.knowledge.opsNoKnowledge')
              : $t('pages.ai.knowledge.opsNoData')
          "
        />
      </template>
    </Table>
  </div>
</template>

<style scoped>
/*
 * 表格自适应高度：antd 的 scroll.y 只是表体 max-height，行数少时表格会缩到内容高度、
 * 分页上方留白。把 wrapper/table 改为纵向 flex，由表体吃掉剩余空间，实现
 * 「表头固定 + 表体滚动 + 分页贴底」，空数据与小屏同样成立。
 */
.document-table-region :deep(.ant-table-wrapper) {
  display: flex;
  flex-direction: column;
  height: 100%;
}

.document-table-region :deep(.ant-spin),
.document-table-region :deep(.ant-spin-container),
.document-table-region :deep(.ant-table),
.document-table-region :deep(.ant-table-container) {
  display: flex;
  flex: 1;
  flex-direction: column;
  min-height: 0;
}

.document-table-region :deep(.ant-table-header),
.document-table-region :deep(.ant-table-pagination) {
  flex: none;
}

.document-table-region :deep(.ant-table-body) {
  flex: 1;
  min-height: 0;
}
</style>
