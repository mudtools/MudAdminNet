<script setup lang="ts">
import type { AiKnowledge } from '@/api/ai/knowledge/model';

import { computed } from 'vue';

import { useAccess } from '@/components/access';
import { formatDateTime } from '@mud/foundation';
import { IconifyIcon } from '@mud/ui/icons';
import { Card, Popconfirm, Switch, Tag, Tooltip } from 'antdv-next';

import { isReferenceBlocked, referenceNames } from './data';

defineOptions({ name: 'AiKnowledgeCard' });

const props = defineProps<{
  record: AiKnowledge;
  statusSaving?: boolean;
}>();

const emit = defineEmits<{
  documents: [record: AiKnowledge];
  edit: [record: AiKnowledge];
  grants: [record: AiKnowledge];
  remove: [record: AiKnowledge];
  toggleStatus: [record: AiKnowledge, checked: boolean];
}>();

const { hasAccessByCodes } = useAccess();
const canChangeStatus = hasAccessByCodes(['ai:knowledge:status']);

const statusEnabled = computed(() => props.record.status === '0');
const blocked = computed(() => isReferenceBlocked(props.record));
const updateText = computed(
  () => formatDateTime(props.record.updateTime ?? undefined) || '-',
);
/** 启用态绿色、停用态中性灰：卡片角落光晕据此着色（纯装饰） */
const surface = computed(() =>
  statusEnabled.value ? 'bg-emerald-500/10' : 'bg-zinc-500/10',
);
</script>

<template>
  <Card
    class="group relative overflow-hidden transition-colors"
    size="small"
    :styles="{
      body: { display: 'flex', flexDirection: 'column', height: '100%' },
    }"
  >
    <!-- 两层同心圆光晕，悬停放大（纯装饰，不参与交互与读屏） -->
    <span
      aria-hidden="true"
      class="pointer-events-none absolute -top-14 -right-14 size-36 rounded-full transition-transform duration-500 group-hover:scale-150 motion-reduce:transition-none"
      :class="surface"
    ></span>
    <span
      aria-hidden="true"
      class="pointer-events-none absolute -top-6 -right-6 size-20 rounded-full transition-transform delay-75 duration-500 group-hover:scale-125 motion-reduce:transition-none"
      :class="surface"
    ></span>

    <div class="relative z-10 flex h-full flex-col gap-2.5">
      <!-- 状态行：启停状态 + 引用告警，右侧启停开关 -->
      <div class="flex flex-wrap items-center gap-1.5">
        <Tag :color="statusEnabled ? 'green' : 'default'">
          {{
            statusEnabled
              ? $t('pages.ai.knowledge.enabled')
              : $t('pages.ai.knowledge.disabled')
          }}
        </Tag>
        <span
          v-if="blocked"
          :title="
            $t('pages.ai.knowledge.referenceBlockedTip', {
              names: referenceNames(record),
            })
          "
        >
          <Tag color="orange">
            {{ $t('pages.ai.knowledge.references') }}
          </Tag>
        </span>
        <span class="ml-auto shrink-0">
          <Switch
            :checked="statusEnabled"
            :checked-children="$t('pages.ai.knowledge.enabled')"
            :disabled="!canChangeStatus || !record.canManage || blocked"
            :loading="statusSaving"
            size="small"
            :un-checked-children="$t('pages.ai.knowledge.disabled')"
            @change="
              (checked: boolean) => emit('toggleStatus', record, checked)
            "
          />
        </span>
      </div>

      <!-- 身份区：图标 + 名称 + 所有者 -->
      <div class="flex items-center gap-2.5">
        <span
          class="bg-muted flex size-9 shrink-0 items-center justify-center rounded-lg"
        >
          <IconifyIcon class="size-5" icon="lucide:database" />
        </span>
        <div class="min-w-0 flex-1">
          <div class="truncate text-sm font-medium" :title="record.name">
            {{ record.name }}
          </div>
          <div
            class="text-muted-foreground mt-0.5 truncate text-xs"
            :title="record.ownerName ?? undefined"
          >
            {{ record.ownerName || '—' }}
            <template v-if="record.deptName"> · {{ record.deptName }}</template>
          </div>
        </div>
      </div>

      <p
        v-if="record.description"
        class="text-muted-foreground line-clamp-2 text-xs leading-5"
        :title="record.description"
      >
        {{ record.description }}
      </p>

      <!-- 信息表：标签列定宽、值列截断，行高一致 -->
      <div
        class="grid grid-cols-[64px_minmax(0,1fr)] items-center gap-x-3 gap-y-1.5 border-t pt-2.5 text-xs"
      >
        <span class="text-muted-foreground shrink-0">
          {{ $t('pages.ai.knowledge.embeddingModel') }}
        </span>
        <span class="truncate" :title="record.embeddingModelName">
          {{ record.embeddingModelName }}
          <span class="text-muted-foreground">
            ·
            {{
              $t('pages.ai.knowledge.dimension', {
                count: record.embeddingDimension,
              })
            }}
          </span>
        </span>

        <span class="text-muted-foreground shrink-0">
          {{ $t('pages.ai.knowledge.chunkingSourceLabel') }}
        </span>
        <span
          class="truncate"
          :title="
            record.activePipelineName ||
            record.chunkingEffectiveSource ||
            $t('pages.ai.knowledge.pipelineEffectiveLibrary')
          "
        >
          {{
            record.activePipelineName ||
            record.chunkingEffectiveSource ||
            $t('pages.ai.knowledge.pipelineEffectiveLibrary')
          }}
        </span>

        <span class="text-muted-foreground shrink-0">
          {{ $t('pages.ai.knowledge.documents') }}
        </span>
        <span class="flex flex-wrap items-center gap-1">
          <Tag color="green">
            {{
              $t('pages.ai.knowledge.readyCount', {
                count: record.readyDocumentCount,
              })
            }}
          </Tag>
          <span class="text-muted-foreground">
            {{
              $t('pages.ai.knowledge.totalCount', {
                count: record.documentCount,
              })
            }}
          </span>
          <Tag v-if="record.failedDocumentCount > 0" color="red">
            {{
              $t('pages.ai.knowledge.failedCount', {
                count: record.failedDocumentCount,
              })
            }}
          </Tag>
          <Tag v-else-if="record.syncingDocumentCount > 0" color="blue">
            {{
              $t('pages.ai.knowledge.syncingCount', {
                count: record.syncingDocumentCount,
              })
            }}
          </Tag>
        </span>

        <span class="text-muted-foreground shrink-0">
          {{ $t('pages.ai.knowledge.references') }}
        </span>
        <span class="flex flex-wrap items-center gap-1">
          <template
            v-if="
              record.publishedReferenceCount +
                record.draftReferenceCount +
                record.archivedReferenceCount >
              0
            "
          >
            <Tag v-if="record.publishedReferenceCount > 0" color="purple">
              {{
                $t('pages.ai.knowledge.publishedCount', {
                  count: record.publishedReferenceCount,
                })
              }}
            </Tag>
            <Tag v-if="record.draftReferenceCount > 0" color="orange">
              {{
                $t('pages.ai.knowledge.draftCount', {
                  count: record.draftReferenceCount,
                })
              }}
            </Tag>
            <Tag v-if="record.archivedReferenceCount > 0">
              {{
                $t('pages.ai.knowledge.archivedCount', {
                  count: record.archivedReferenceCount,
                })
              }}
            </Tag>
          </template>
          <span v-else class="text-muted-foreground">
            {{ $t('pages.ai.knowledge.unbound') }}
          </span>
        </span>

        <span class="text-muted-foreground shrink-0">
          {{ $t('pages.ai.knowledge.updateTime') }}
        </span>
        <span class="truncate" :title="updateText">{{ updateText }}</span>
      </div>

      <!-- 操作区固定在卡片底部 -->
      <div class="mt-auto flex flex-wrap items-center gap-0.5 border-t pt-1.5">
        <action-button
          v-access:code="['ai:knowledge:document:list']"
          :disabled="!record.canQuery"
          @click="emit('documents', record)"
        >
          {{ $t('pages.ai.knowledge.documents') }}
        </action-button>
        <action-button
          v-access:code="['ai:knowledge:permission:set']"
          :disabled="!record.canManage"
          @click="emit('grants', record)"
        >
          {{ $t('pages.ai.knowledge.grantsAction') }}
        </action-button>
        <action-button
          v-access:code="['ai:knowledge:edit']"
          :disabled="!record.canManage"
          @click="emit('edit', record)"
        >
          {{ $t('pages.common.edit') }}
        </action-button>
        <span class="ml-auto">
          <Tooltip
            :title="
              blocked
                ? $t('pages.ai.knowledge.referenceBlockedTip', {
                    names: referenceNames(record),
                  })
                : undefined
            "
          >
            <Popconfirm
              :disabled="!record.canManage || blocked"
              :title="
                blocked
                  ? $t('pages.ai.knowledge.referenceBlockedConfirm', {
                      names: referenceNames(record),
                      draft: record.draftReferenceCount,
                      published: record.publishedReferenceCount,
                    })
                  : $t('pages.ai.knowledge.deleteConfirm')
              "
              @confirm="emit('remove', record)"
            >
              <action-button
                v-access:code="['ai:knowledge:remove']"
                danger
                :disabled="!record.canManage || blocked"
              >
                {{ $t('pages.common.delete') }}
              </action-button>
            </Popconfirm>
          </Tooltip>
        </span>
      </div>
    </div>
  </Card>
</template>
