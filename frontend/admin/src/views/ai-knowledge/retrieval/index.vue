<script setup lang="ts">
import type { AiKnowledgePreviewTarget } from '@/api/ai/knowledge/model';

import type { RecallTarget } from '../components/recall-workbench.vue';

import { computed, onMounted, ref } from 'vue';

import { aiKnowledgePreviewTargets } from '@/api/ai/knowledge';
import { useAccess } from '@/components/access';
import { useI18n } from '@mud/ui/locales';
import { Alert, Empty, message, Select, Spin } from 'antdv-next';

import RecallWorkbench from '../components/recall-workbench.vue';

defineOptions({ name: 'AiKnowledgeRetrieval' });

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};
const { hasAccessByCodes } = useAccess();

/** 召回测试最多同查库数（与后端预览校验一致） */
const MaxTargets = 20;

const canRead = computed(() => hasAccessByCodes(['ai:knowledge:read']));

const loading = ref(false);
const targets = ref<AiKnowledgePreviewTarget[]>([]);
const selectedIds = ref<string[]>([]);

const selectedTargets = computed<RecallTarget[]>(() =>
  selectedIds.value
    .map((id) => targets.value.find((target) => String(target.id) === id))
    .filter((target): target is AiKnowledgePreviewTarget => Boolean(target))
    .map((target) => ({
      enabled: target.enabled,
      id: String(target.id),
      metadataSchemaJson: target.metadataSchemaJson ?? null,
      name: target.name,
      readyCount: target.readyCount,
      rerankModelKey: target.rerankModelKey ?? null,
    })),
);

const libraryOptions = computed(() =>
  targets.value.map((target) => ({
    disabled: !target.enabled,
    label:
      `${target.name}（${t('pages.ai.knowledge.readyCount', { count: target.readyCount })}）` +
      (target.enabled
        ? ''
        : ` · ${t('pages.ai.knowledge.previewTargetDisabled', { name: target.name })}`) +
      (target.embeddingModelUnavailable
        ? ` · ${t('pages.ai.knowledge.modelDisabled')}`
        : ''),
    value: String(target.id),
  })),
);

async function loadTargets() {
  loading.value = true;
  try {
    targets.value = await aiKnowledgePreviewTargets();
  } catch (caught) {
    message.error(
      caught instanceof Error
        ? caught.message
        : t('pages.ai.knowledge.targetsLoadFailed'),
    );
  } finally {
    loading.value = false;
  }
}

function handleChange(value: string[]) {
  if (value.length > MaxTargets) {
    message.warning(t('pages.ai.knowledge.targetLimit', { max: MaxTargets }));
    selectedIds.value = value.slice(0, MaxTargets);
    return;
  }
  selectedIds.value = value;
}

onMounted(loadTargets);
</script>

<template>
  <div class="flex h-full min-h-0 gap-3">
    <!-- 左栏：库选择（可搜、可多选 1–20） -->
    <div class="flex w-72 shrink-0 flex-col gap-2">
      <span class="text-sm font-medium">
        {{ $t('pages.ai.knowledge.retrievalLibraryLabel') }}
      </span>
      <Spin :spinning="loading">
        <Select
          v-if="targets.length > 0"
          v-model:value="selectedIds"
          class="w-full"
          mode="multiple"
          :options="libraryOptions"
          :placeholder="
            $t('pages.ai.knowledge.retrievalLibraryPlaceholder', {
              max: MaxTargets,
            })
          "
          show-search
          option-filter-prop="label"
          @change="handleChange"
        />
        <Empty
          v-else-if="!loading"
          :description="$t('pages.ai.knowledge.targetsEmpty')"
        />
      </Spin>
      <Alert
        v-if="selectedIds.length >= MaxTargets"
        class="text-xs"
        :message="$t('pages.ai.knowledge.targetLimit', { max: MaxTargets })"
        show-icon
        type="warning"
      />
      <p class="text-muted-foreground text-xs">
        {{ $t('pages.ai.knowledge.retrievalHint') }}
      </p>
    </div>

    <!-- 右栏：参数与结果（与工作台共用同一实现） -->
    <div class="min-w-0 flex-1">
      <RecallWorkbench
        v-if="selectedTargets.length > 0"
        :can-read="canRead"
        :show-export="selectedTargets.length > 0"
        :targets="selectedTargets"
      />
      <div
        v-else
        class="bg-muted/40 flex h-full items-center justify-center rounded-lg"
      >
        <Empty :description="$t('pages.ai.knowledge.retrievalSelectHint')" />
      </div>
    </div>
  </div>
</template>
