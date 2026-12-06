<script setup lang="ts">
import type { AiAgentVersionReference } from '@/api/ai/knowledge/model';

import { computed, ref, watch } from 'vue';
import { useRouter } from 'vue-router';

import { aiKnowledgeReferences } from '@/api/ai/knowledge';
import { useAccess } from '@/components/access';
import { useI18n } from '@mud/ui/locales';
import { Alert, Empty, Spin, Tag } from 'antdv-next';

defineOptions({ name: 'AiKnowledgeReferencesPanel' });

const props = defineProps<{ canQuery: boolean; knowledgeId: string }>();

const router = useRouter();
const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};
const { hasAccessByCodes } = useAccess();

const canList = computed(
  () => hasAccessByCodes(['ai:knowledge:reference:list']) && props.canQuery,
);

const loading = ref(false);
const error = ref('');
const references = ref<AiAgentVersionReference[]>([]);

/** 引用状态 → 标签配色 / 文案 / 排序权重（已发布 → 草稿 → 历史） */
const STATUS_META: Record<
  string,
  { color: string; label: string; order: number }
> = {
  Archived: {
    color: 'default',
    label: 'pages.system.aiKnowledge.archivedLabel',
    order: 3,
  },
  Draft: {
    color: 'orange',
    label: 'pages.system.aiKnowledge.draftLabel',
    order: 2,
  },
  Published: {
    color: 'green',
    label: 'pages.system.aiKnowledge.publishedLabel',
    order: 1,
  },
};

function statusMeta(status: string) {
  return (
    STATUS_META[status] ?? {
      color: 'default',
      label: 'pages.system.aiKnowledge.archivedLabel',
      order: 9,
    }
  );
}

/** 按「已发布 → 草稿 → 历史」排序，同级保持接口返回顺序 */
const sortedReferences = computed(() =>
  [...references.value].sort(
    (left, right) =>
      statusMeta(left.status).order - statusMeta(right.status).order,
  ),
);

/** 摘要条只展示有数据的状态，避免整屏都是 0 */
const summaryGroups = computed(() =>
  Object.entries(STATUS_META)
    .map(([key, meta]) => ({
      ...meta,
      count: references.value.filter((item) => item.status === key).length,
      key,
    }))
    .filter((group) => group.count > 0)
    .sort((left, right) => left.order - right.order),
);

async function load() {
  if (!canList.value) {
    references.value = [];
    return;
  }
  loading.value = true;
  try {
    references.value = await aiKnowledgeReferences(props.knowledgeId);
    error.value = '';
  } catch (caught) {
    references.value = [];
    error.value =
      caught instanceof Error
        ? caught.message
        : t('pages.system.aiKnowledge.referencesLoadFailed');
  } finally {
    loading.value = false;
  }
}

function openAgent(item: AiAgentVersionReference) {
  void router.push({
    path: '/ai/agent',
    query: {
      agentId: String(item.agentId),
      agentName: item.agentName,
      versionId: String(item.agentVersionId),
    },
  });
}

watch(
  () => [props.knowledgeId, canList.value],
  () => void load(),
  { immediate: true },
);
</script>

<template>
  <div class="flex h-full min-h-0 flex-col gap-3">
    <Alert v-if="error" :message="error" show-icon type="error" />
    <div v-if="!canList" class="flex flex-1 items-center justify-center">
      <Empty
        :description="$t('pages.system.aiKnowledge.referencesNoPermission')"
      />
    </div>
    <template v-else>
      <!-- 摘要条：按引用状态分组计数，一眼看出被哪些版本占用 -->
      <div
        class="bg-card flex flex-wrap items-center gap-x-3 gap-y-2 rounded-lg border px-4 py-2.5"
      >
        <span class="text-sm font-medium">
          {{ $t('pages.system.aiKnowledge.referencesSummary') }}
        </span>
        <Tag
          v-for="group in summaryGroups"
          :key="group.key"
          :color="group.color"
        >
          {{ $t(group.label) }} {{ group.count }}
        </Tag>
        <span class="text-muted-foreground ml-auto text-xs">
          {{
            $t('pages.system.aiKnowledge.referencesTotal', {
              count: references.length,
            })
          }}
        </span>
      </div>

      <div class="min-h-0 flex-1 overflow-auto">
        <div
          v-if="loading && references.length === 0"
          class="flex h-full items-center justify-center"
        >
          <Spin />
        </div>
        <div
          v-else-if="references.length === 0"
          class="flex h-full items-center justify-center"
        >
          <Empty :description="$t('pages.system.aiKnowledge.noReferences')" />
        </div>
        <div
          v-else
          class="grid grid-cols-1 gap-3 md:grid-cols-2 2xl:grid-cols-3"
        >
          <div
            v-for="item in sortedReferences"
            :key="item.agentVersionId"
            class="bg-card hover:border-primary focus-visible:border-primary flex cursor-pointer flex-col gap-1.5 rounded-lg border p-3 transition-colors outline-none"
            role="button"
            tabindex="0"
            :title="$t('pages.system.aiKnowledge.clickAgent')"
            @click="openAgent(item)"
            @keydown.enter="openAgent(item)"
          >
            <div class="flex items-start justify-between gap-2">
              <span class="min-w-0 truncate text-sm font-medium">
                {{ item.agentName }}
              </span>
              <Tag :color="statusMeta(item.status).color" class="shrink-0">
                {{ $t(statusMeta(item.status).label) }}
              </Tag>
            </div>
            <span
              class="text-muted-foreground truncate font-mono text-xs"
              :title="item.agentKey"
            >
              {{ item.agentKey }}
            </span>
            <div
              class="mt-auto flex items-center justify-between gap-2 text-xs"
            >
              <span class="text-muted-foreground">
                {{
                  $t('pages.system.aiKnowledge.versionLabel', {
                    version: item.versionNo,
                  })
                }}
              </span>
              <span class="text-primary">
                {{ $t('pages.system.aiKnowledge.viewAgent') }}
              </span>
            </div>
          </div>
        </div>
      </div>
    </template>
  </div>
</template>
