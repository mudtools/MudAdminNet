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

const groups = computed(() =>
  [
    {
      color: 'green',
      items: references.value.filter((item) => item.status === 'Published'),
      key: 'Published',
      label: t('pages.system.aiKnowledge.publishedLabel'),
    },
    {
      color: 'orange',
      items: references.value.filter((item) => item.status === 'Draft'),
      key: 'Draft',
      label: t('pages.system.aiKnowledge.draftLabel'),
    },
    {
      color: 'default',
      items: references.value.filter((item) => item.status === 'Archived'),
      key: 'Archived',
      label: t('pages.system.aiKnowledge.archivedLabel'),
    },
  ].filter((group) => group.items.length > 0),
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
  <Spin :spinning="loading">
    <Alert v-if="error" class="mb-3" :message="error" show-icon type="error" />
    <Empty
      v-if="!canList"
      :description="$t('pages.system.aiKnowledge.referencesNoPermission')"
    />
    <template v-else>
      <div v-if="groups.length === 0" class="text-muted-foreground text-sm">
        {{ $t('pages.system.aiKnowledge.noReferences') }}
      </div>
      <div v-for="group in groups" :key="group.key" class="mb-4">
        <div class="mb-2 flex items-center gap-2">
          <Tag :color="group.color">{{ group.label }}</Tag>
          <span class="text-muted-foreground text-xs">
            {{
              $t('pages.system.aiKnowledge.versionCount', {
                count: group.items.length,
              })
            }}
          </span>
        </div>
        <div class="space-y-2">
          <div
            v-for="item in group.items"
            :key="item.agentVersionId"
            class="bg-muted/40 hover:bg-muted flex cursor-pointer items-center justify-between gap-3 rounded-lg px-3 py-2"
            :title="$t('pages.system.aiKnowledge.clickAgent')"
            @click="openAgent(item)"
          >
            <div class="min-w-0">
              <div class="truncate font-medium">{{ item.agentName }}</div>
              <div class="text-muted-foreground truncate text-xs">
                {{ item.agentKey }} ·
                {{
                  $t('pages.system.aiKnowledge.versionLabel', {
                    version: item.versionNo,
                  })
                }}
              </div>
            </div>
            <Tag :color="group.color">{{ group.label }}</Tag>
          </div>
        </div>
      </div>
    </template>
  </Spin>
</template>
