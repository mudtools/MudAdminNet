<script setup lang="ts">
import type { AiKnowledgePreviewTarget } from '@/api/ai/knowledge/model';

import type { RecallTarget } from '../components/recall-workbench.vue';

import { computed, onMounted, ref, watch } from 'vue';

import {
  aiKnowledgeLimits,
  aiKnowledgePreviewTargets,
} from '@/api/ai/knowledge';
import { useAccess } from '@/components/access';
import { useI18n } from '@mud/ui/locales';
import { Alert, Button, Empty, message, Select, Spin } from 'antdv-next';

import RecallWorkbench from '../components/recall-workbench.vue';

defineOptions({ name: 'AiKnowledgeRetrieval' });

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};
const { hasAccessByCodes } = useAccess();

/** 同查库数上限的本地兜底：/limits 拉取失败时保守取值，与后端校验口径一致。 */
const FallbackMaxTargets = 20;

const canRead = computed(() => hasAccessByCodes(['ai:knowledge:read']));

const loading = ref(false);
const loadFailed = ref(false);
const targets = ref<AiKnowledgePreviewTarget[]>([]);
const selectedIds = ref<string[]>([]);
/** 最近一次合法选择：超限触发「明确拒绝」时把控件回滚到该快照，而非静默截断。 */
const lastValidIds = ref<string[]>([]);
/** 同查库数上限由 /limits 下发，避免前后端各自硬编码漂移。 */
const maxTargets = ref(FallbackMaxTargets);

watch(selectedIds, (value) => {
  if (value.length <= maxTargets.value) {
    lastValidIds.value = [...value];
  }
});

const selectedTargets = computed<RecallTarget[]>(() =>
  selectedIds.value
    .map((id) => targets.value.find((target) => String(target.id) === id))
    .filter((target): target is AiKnowledgePreviewTarget => Boolean(target))
    .map((target) => ({
      embeddingModelUnavailable: target.embeddingModelUnavailable,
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
    // 停用库与向量模型不可用的库都禁选：后者提交后必然检索失败，选择阶段即拦截。
    disabled: !target.enabled || target.embeddingModelUnavailable,
    label:
      `${target.name}（${t('pages.ai.knowledge.readyCount', { count: target.readyCount })}` +
      // 就绪数为 0 时明确标注，避免把「还没索引好」误当「没有匹配内容」（IM-02）。
      (target.readyCount === 0
        ? ` · ${t('pages.ai.knowledge.previewTargetNoReady')}`
        : '') +
      `）` +
      (target.enabled
        ? ''
        : ` · ${t('pages.ai.knowledge.previewTargetDisabled', { name: target.name })}`) +
      (target.embeddingModelUnavailable
        ? ` · ${t('pages.ai.knowledge.previewTargetModelUnavailable')}`
        : ''),
    value: String(target.id),
  })),
);

async function loadLimits() {
  try {
    const limits = await aiKnowledgeLimits();
    if (limits.maxPreviewTargets > 0) {
      maxTargets.value = limits.maxPreviewTargets;
    }
  } catch {
    // 拉取失败保留本地兜底上限，不阻断库列表加载与后续重试。
  }
}

async function loadTargets() {
  loading.value = true;
  loadFailed.value = false;
  try {
    targets.value = await aiKnowledgePreviewTargets();
  } catch (caught) {
    loadFailed.value = true;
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
  if (value.length > maxTargets.value) {
    // 明确拒绝：不改写用户已有选择，控件回滚到最近一次合法值，并说明如何处理。
    selectedIds.value = [...lastValidIds.value];
    message.warning(
      t('pages.ai.knowledge.targetLimitExceeded', { max: maxTargets.value }),
    );
    return;
  }
  selectedIds.value = value;
}

onMounted(() => {
  void loadLimits();
  void loadTargets();
});
</script>

<template>
  <div class="flex h-full min-h-0 gap-3">
    <!-- 左栏：库选择（可搜、可多选 1–max） -->
    <div class="flex w-80 shrink-0 flex-col gap-2">
      <div class="flex items-center justify-between">
        <span class="text-sm font-medium">
          {{ $t('pages.ai.knowledge.retrievalLibraryLabel') }}
        </span>
        <!-- 库列表手动刷新入口：不只错误态可用，新增/停用后可主动拉取最新状态（IM-06） -->
        <Button
          size="small"
          type="link"
          :loading="loading"
          @click="loadTargets"
        >
          {{ $t('pages.ai.knowledge.targetsReload') }}
        </Button>
      </div>
      <Spin :spinning="loading">
        <Select
          v-if="targets.length > 0"
          v-model:value="selectedIds"
          class="w-full"
          mode="multiple"
          max-tag-count="responsive"
          :options="libraryOptions"
          :placeholder="
            $t('pages.ai.knowledge.retrievalLibraryPlaceholder', {
              max: maxTargets,
            })
          "
          show-search
          option-filter-prop="label"
          @change="handleChange"
        />
        <Empty
          v-else-if="!loading && !loadFailed"
          :description="$t('pages.ai.knowledge.targetsEmpty')"
        />
        <div
          v-else-if="!loading && loadFailed"
          class="bg-muted/40 flex flex-col items-center justify-center gap-2 rounded-lg px-3 py-6"
        >
          <Empty :description="$t('pages.ai.knowledge.targetsLoadFailed')" />
          <Button size="small" @click="loadTargets">
            {{ $t('pages.ai.knowledge.targetsReload') }}
          </Button>
        </div>
      </Spin>
      <Alert
        v-if="selectedIds.length >= maxTargets"
        class="text-xs"
        :message="$t('pages.ai.knowledge.targetLimit', { max: maxTargets })"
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
        :show-export="true"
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
