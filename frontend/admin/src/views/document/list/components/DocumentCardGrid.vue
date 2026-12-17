<script setup lang="ts">
import type { DocumentItem } from '@/api/document/model';

import type { DocumentTranslator } from '../document-list-model';

import { computed } from 'vue';

import { renderDict } from '@/utils/render';
import { documentFileTypeMeta, formatFileSize } from '@/views/document/shared';
import { DictEnum } from '@mud/foundation';
import { CardViewPanel } from '@mud/ui/business/card-view-panel';
import { useI18n } from '@mud/ui/locales';
import { Card, Checkbox, Empty, Tag } from 'antdv-next';

import DocumentCardActions from '../document-card-actions.vue';
import DocumentFileBadge from '../document-file-badge.vue';
import {
  createCardPermissions,
  formatDocumentTime,
  KNOWLEDGE_STATUS_META,
  knowledgeStatusLabel as toKnowledgeStatusLabel,
} from '../document-list-model';

defineOptions({ name: 'DocumentCardGrid' });

const props = defineProps<{
  cardPermissions: ReturnType<typeof createCardPermissions>;
  loading: boolean;
  pageNum: number;
  rows: DocumentItem[];
  selectedKeys: string[];
  totalPages: number;
}>();

const emit = defineEmits<{
  download: [record: DocumentItem];
  edit: [record: DocumentItem];
  knowledge: [record: DocumentItem];
  next: [];
  permission: [record: DocumentItem];
  prev: [];
  preview: [record: DocumentItem];
  remove: [record: DocumentItem];
  share: [record: DocumentItem];
  status: [record: DocumentItem];
  toggleSelect: [id: string, checked: boolean];
}>();

const { t } = useI18n() as unknown as { t: DocumentTranslator };

const selectedSet = computed(() => new Set(props.selectedKeys));

function isRowSelected(id: number | string) {
  return selectedSet.value.has(String(id));
}
</script>

<template>
  <CardViewPanel
    :loading="loading"
    :page-num="pageNum"
    :rows="rows"
    :total-pages="totalPages"
    @next="emit('next')"
    @prev="emit('prev')"
  >
    <template #empty>
      <Empty :description="$t('pages.document.list.empty')" />
    </template>
    <template #default="{ record }">
      <Card
        class="group relative overflow-hidden"
        size="small"
        :class="isRowSelected(record.id) ? 'border-primary' : ''"
      >
        <!-- 按文件类型着色的角落光晕：悬停时放大，纯装饰，不参与交互与读屏 -->
        <span
          aria-hidden="true"
          class="pointer-events-none absolute -top-12 -right-12 size-32 rounded-full transition-transform duration-500 group-hover:scale-150 motion-reduce:transition-none"
          :class="documentFileTypeMeta(record.fileSuffix).surface"
        ></span>
        <span
          aria-hidden="true"
          class="pointer-events-none absolute -top-5 -right-5 size-16 rounded-full transition-transform delay-75 duration-500 group-hover:scale-125 motion-reduce:transition-none"
          :class="documentFileTypeMeta(record.fileSuffix).surface"
        ></span>
        <div class="relative z-10">
          <div class="flex items-start gap-2">
            <Checkbox
              :checked="isRowSelected(record.id)"
              @update:checked="
                (checked) =>
                  emit('toggleSelect', String(record.id), Boolean(checked))
              "
            />
            <div class="min-w-0 flex-1">
              <div class="truncate font-medium" :title="record.name">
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
            <DocumentFileBadge :file-suffix="record.fileSuffix" />
          </div>
          <div class="mt-3 flex flex-wrap items-center gap-2 text-xs">
            <component
              :is="
                renderDict(record.status ?? '', DictEnum.DOCUMENT_STATUS, {
                  fallback: record.status ?? '',
                })
              "
            />
            <Tag>
              {{
                record.categoryName || $t('pages.document.list.uncategorized')
              }}
            </Tag>
            <Tag
              v-for="tag in record.tags || []"
              :key="tag.id"
              :color="tag.color"
            >
              {{ tag.name }}
            </Tag>
            <Tag
              v-for="item in record.knowledgeImports || []"
              :key="`knowledge-${item.knowledgeId}`"
              :color="KNOWLEDGE_STATUS_META[item.status]?.color"
              :title="`${item.knowledgeName}：${toKnowledgeStatusLabel(item.status, t)}`"
            >
              {{
                $t('pages.document.list.knowledgeTag', {
                  name: item.knowledgeName,
                })
              }}
            </Tag>
          </div>
          <div
            class="text-muted-foreground mt-3 flex flex-wrap items-center gap-x-3 gap-y-1 text-xs"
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
          <div class="mt-3 border-t pt-2">
            <DocumentCardActions
              v-bind="cardPermissions"
              :allowed-actions="record.allowedActions"
              :record="record"
              @download="emit('download', $event)"
              @edit="emit('edit', $event)"
              @knowledge="emit('knowledge', $event)"
              @permission="emit('permission', $event)"
              @preview="emit('preview', $event)"
              @remove="emit('remove', $event)"
              @share="emit('share', $event)"
              @status="emit('status', $event)"
            />
          </div>
        </div>
      </Card>
    </template>
  </CardViewPanel>
</template>
