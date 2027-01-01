<script setup lang="ts">
import type { DocumentItem } from '@/api/document/model';

import type { DocumentActionFlags } from '../document-list-model';

import { computed } from 'vue';

import { renderDict } from '@/utils/render';
import { knowledgeStatusColor } from '@/views/document/knowledge-status';
import {
  documentFileTypeMeta,
  formatDocumentTime,
  formatFileSize,
} from '@/views/document/shared';
import { DictEnum } from '@mud/foundation';
import { CardViewPanel } from '@mud/ui/business/card-view-panel';
import {
  CardActions,
  EntityCard,
  TagOverflowGroup,
} from '@mud/ui/business/entity-card';
import { useMudI18n } from '@mud/ui/locales';
import { Checkbox, Tag } from 'antdv-next';

import DocumentFileBadge from '../document-file-badge.vue';
import {
  canBatchSelect,
  createDocumentCardActions,
} from '../document-list-model';

defineOptions({ name: 'DocumentCardGrid' });

const props = defineProps<{
  cardPermissions: DocumentActionFlags;
  filtered?: boolean;
  pageNum: number;
  pageSize: number;
  refreshing?: boolean;
  rows: DocumentItem[];
  selectedKeys: string[];
  status?: 'error' | 'loading' | 'success';
  total: number;
}>();

const emit = defineEmits<{
  action: [key: string, record: DocumentItem];
  clearFilters: [];
  retry: [];
  toggleSelect: [id: string, checked: boolean];
  'update:pageNum': [page: number];
  'update:pageSize': [size: number];
}>();

const { t } = useMudI18n();

const selectedSet = computed(() => new Set(props.selectedKeys));

function isRowSelected(id: number | string) {
  return selectedSet.value.has(String(id));
}

/** 标签与知识库导入合并计数，最多平铺 3 个，其余收进 +N 浮层 */
function tagItems(record: DocumentItem) {
  return [
    ...(record.tags ?? []).map((tag) => ({
      color: tag.color,
      key: `tag-${tag.id}`,
      label: tag.name,
    })),
    ...(record.knowledgeImports ?? []).map((item) => ({
      color: knowledgeStatusColor(item.status),
      key: `knowledge-${item.knowledgeId}`,
      label: t('pages.document.list.knowledgeTag', {
        name: item.knowledgeName,
      }),
    })),
  ];
}

function actionsFor(record: DocumentItem) {
  return createDocumentCardActions(
    record,
    props.cardPermissions,
    t,
    (key, row) => emit('action', key, row),
  );
}
</script>

<template>
  <CardViewPanel
    :empty-text="$t('pages.document.list.empty')"
    :filtered="filtered"
    :page-num="pageNum"
    :page-size="pageSize"
    :refreshing="refreshing"
    :rows="rows"
    :status="status"
    :total="total"
    @clear-filters="emit('clearFilters')"
    @retry="emit('retry')"
    @update:page-num="(page) => emit('update:pageNum', page)"
    @update:page-size="(size) => emit('update:pageSize', size)"
  >
    <template #default="{ record }">
      <EntityCard :selected="isRowSelected(record.id)">
        <template #identity>
          <div class="flex min-w-0 flex-1 items-start gap-2">
            <Checkbox
              :checked="isRowSelected(record.id)"
              :disabled="!canBatchSelect(record)"
              @update:checked="
                (checked) =>
                  emit('toggleSelect', String(record.id), Boolean(checked))
              "
            />
            <div class="min-w-0 flex-1">
              <div class="truncate text-sm font-medium" :title="record.name">
                {{ record.name }}
              </div>
              <div class="mt-1 flex min-w-0 items-center gap-1.5 text-xs">
                <span
                  class="text-muted-foreground shrink-0 font-mono font-medium uppercase"
                >
                  {{ documentFileTypeMeta(record.fileSuffix).label }}
                </span>
                <span
                  class="text-muted-foreground truncate"
                  :title="record.code"
                >
                  {{ record.code }}
                </span>
              </div>
            </div>
          </div>
        </template>

        <template #corner>
          <DocumentFileBadge :file-suffix="record.fileSuffix" />
        </template>

        <template #tags>
          <component
            :is="
              renderDict(record.status ?? '', DictEnum.DOCUMENT_STATUS, {
                fallback: record.status ?? '',
              })
            "
          />
          <Tag>
            {{ record.categoryName || $t('pages.document.list.uncategorized') }}
          </Tag>
          <TagOverflowGroup
            v-if="tagItems(record).length"
            :items="tagItems(record)"
            :max="3"
          />
        </template>

        <template #meta>
          <div
            class="text-muted-foreground flex flex-wrap items-center gap-x-3 gap-y-1 text-xs"
          >
            <span>
              {{
                $t('pages.document.list.sizeLabel', {
                  size: formatFileSize(record.fileSize),
                })
              }}
            </span>
            <span>
              {{
                $t('pages.document.list.ownerLabel', {
                  owner: record.ownerName || record.ownerId,
                })
              }}
            </span>
            <span>
              {{
                $t('pages.document.list.updatedLabel', {
                  time: formatDocumentTime(record.updateTime),
                })
              }}
            </span>
          </div>
        </template>

        <template #actions>
          <CardActions :items="actionsFor(record)" />
        </template>
      </EntityCard>
    </template>
  </CardViewPanel>
</template>
