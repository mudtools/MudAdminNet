<script setup lang="ts">
import type { AiKnowledgePreviewTarget } from '@/api/ai/knowledge/model';

import type { RecallTarget } from '../components/recall-workbench.vue';

import { computed, onMounted, ref, watch } from 'vue';

import {
  aiKnowledgeLimits,
  aiKnowledgePreviewTargets,
} from '@/api/ai/knowledge';
import { Page } from '@/components';
import { useAccess } from '@/components/access';
import { SyncOutlined } from '@antdv-next/icons';
import { useI18n } from '@mud/ui/locales';
import {
  Alert,
  Button,
  Checkbox,
  Empty,
  Input,
  message,
  SpaceCompact,
  Spin,
  Tag,
} from 'antdv-next';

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
/** 左侧列表本地搜索关键字：可测库数量有限，前端过滤即可，不额外发请求。 */
const keyword = ref('');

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
      queryExpansionEnabled: target.queryExpansionEnabled ?? false,
      readyCount: target.readyCount,
      rerankModelKey: target.rerankModelKey ?? null,
    })),
);

/** 关键字过滤后的可选库；空关键字展示全部。 */
const filteredTargets = computed(() => {
  const query = keyword.value.trim().toLowerCase();
  if (!query) {
    return targets.value;
  }
  return targets.value.filter((target) =>
    target.name.toLowerCase().includes(query),
  );
});

/** 停用库与向量模型不可用的库都禁选：后者提交后必然检索失败，选择阶段即拦截。 */
function isDisabled(target: AiKnowledgePreviewTarget): boolean {
  return !target.enabled || target.embeddingModelUnavailable;
}

function isSelected(target: AiKnowledgePreviewTarget): boolean {
  return selectedIds.value.includes(String(target.id));
}

/** 禁选原因：仅用于悬停提示，不改变禁选判定。 */
function disabledReason(target: AiKnowledgePreviewTarget): string | undefined {
  if (!target.enabled) {
    return t('pages.ai.knowledge.previewTargetDisabled', { name: target.name });
  }
  if (target.embeddingModelUnavailable) {
    return t('pages.ai.knowledge.previewTargetModelUnavailable');
  }
  return undefined;
}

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
    // 刷新后剔除已被删除的库，避免已选计数虚高（选择阶段不可见的库也不会被召回）。
    const validIds = new Set(targets.value.map((target) => String(target.id)));
    const kept = selectedIds.value.filter((id) => validIds.has(id));
    if (kept.length !== selectedIds.value.length) {
      selectedIds.value = kept;
    }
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

/** 列表勾选：超限回滚与禁选判断统一收敛在 handleChange / isDisabled。 */
function toggle(target: AiKnowledgePreviewTarget, checked: boolean) {
  if (isDisabled(target)) {
    return;
  }
  const id = String(target.id);
  handleChange(
    checked
      ? [...selectedIds.value, id]
      : selectedIds.value.filter((value) => value !== id),
  );
}

onMounted(() => {
  void loadLimits();
  void loadTargets();
});
</script>

<template>
  <Page :auto-content-height="true">
    <div class="flex h-full gap-3">
      <!-- 左栏：知识库选择面板（固定宽度卡片，与系统用户页部门树同构） -->
      <aside
        class="bg-card flex w-[300px] shrink-0 flex-col overflow-hidden rounded-lg"
      >
        <div class="border-b px-3 py-2.5">
          <div class="flex items-center justify-between gap-2">
            <span class="text-[16px] font-medium">
              {{ $t('pages.ai.knowledge.retrievalLibraryLabel') }}
            </span>
            <!-- 已选 / 上限常驻可见，避免选到上限才发现被拒 -->
            <span class="text-muted-foreground text-xs">
              {{ selectedIds.length }} / {{ maxTargets }}
            </span>
          </div>
        </div>

        <div class="px-3 py-2">
          <SpaceCompact class="w-full">
            <Input
              v-model:value="keyword"
              allow-clear
              :placeholder="$t('pages.common.search')"
            />
            <!-- 手动刷新入口：新增/停用库后无需重新进入页面即可拉取最新状态 -->
            <a-button :loading="loading" @click="loadTargets">
              <SyncOutlined class="text-primary" />
            </a-button>
          </SpaceCompact>
        </div>

        <div class="min-h-0 flex-1 overflow-y-auto px-2 pb-2">
          <!-- 首次加载：库未到，先占位，避免出现"暂无可测试"的误导空态 -->
          <div
            v-if="targets.length === 0 && loading"
            class="flex items-center justify-center py-12"
          >
            <Spin />
          </div>
          <div
            v-else-if="targets.length === 0 && loadFailed"
            class="flex flex-col items-center gap-2 px-2 py-8"
          >
            <Empty
              :image="Empty.PRESENTED_IMAGE_SIMPLE"
              :description="$t('pages.ai.knowledge.targetsLoadFailed')"
            />
            <Button size="small" @click="loadTargets">
              {{ $t('pages.ai.knowledge.targetsReload') }}
            </Button>
          </div>
          <div v-else-if="targets.length === 0" class="px-2 py-8">
            <Empty
              :image="Empty.PRESENTED_IMAGE_SIMPLE"
              :description="$t('pages.ai.knowledge.targetsEmpty')"
            />
          </div>
          <div v-else class="flex flex-col gap-0.5">
            <div
              v-for="target in filteredTargets"
              :key="target.id"
              class="flex items-start gap-2 rounded-md px-2 py-2 transition-colors"
              :class="[
                isDisabled(target)
                  ? 'cursor-not-allowed opacity-60'
                  : 'hover:bg-muted cursor-pointer',
                isSelected(target) ? 'bg-primary/10' : '',
              ]"
              :title="disabledReason(target)"
              @click="toggle(target, !isSelected(target))"
            >
              <Checkbox
                class="mt-0.5 shrink-0"
                :checked="isSelected(target)"
                :disabled="isDisabled(target)"
                @click.stop
                @update:checked="toggle(target, $event === true)"
              />
              <div class="min-w-0 flex-1">
                <div class="flex items-center gap-1.5">
                  <span
                    class="icon-[lucide--book-open] text-muted-foreground size-3.5 shrink-0"
                  ></span>
                  <span
                    class="truncate text-sm font-medium"
                    :title="target.name"
                  >
                    {{ target.name }}
                  </span>
                </div>
                <div class="mt-1 flex flex-wrap items-center gap-1">
                  <Tag v-if="!target.enabled">
                    {{ $t('pages.ai.knowledge.disabled') }}
                  </Tag>
                  <Tag v-if="target.embeddingModelUnavailable" color="red">
                    {{ $t('pages.ai.knowledge.previewTargetModelUnavailable') }}
                  </Tag>
                  <Tag :color="target.readyCount > 0 ? 'green' : 'orange'">
                    {{
                      target.readyCount > 0
                        ? $t('pages.ai.knowledge.readyCount', {
                            count: target.readyCount,
                          })
                        : $t('pages.ai.knowledge.previewTargetNoReady')
                    }}
                  </Tag>
                </div>
              </div>
            </div>
            <!-- 有库但关键字过滤为空：与"没有可测试库"区分 -->
            <div v-if="filteredTargets.length === 0" class="px-2 py-8">
              <Empty
                :image="Empty.PRESENTED_IMAGE_SIMPLE"
                :description="$t('pages.ai.knowledge.retrievalNoMatch')"
              />
            </div>
          </div>
        </div>

        <div class="flex flex-col gap-2 border-t px-3 py-2.5">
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
      </aside>

      <!-- 右栏：参数与结果（与工作台共用同一实现） -->
      <div class="flex min-w-0 flex-1 flex-col gap-3 overflow-hidden">
        <div
          v-if="selectedTargets.length > 0"
          class="bg-card flex min-h-0 flex-1 flex-col overflow-hidden rounded-lg p-3"
        >
          <RecallWorkbench
            :can-read="canRead"
            :show-export="true"
            :targets="selectedTargets"
          />
        </div>
        <div
          v-else
          class="bg-card flex min-h-0 flex-1 items-center justify-center rounded-lg"
        >
          <Empty :description="$t('pages.ai.knowledge.retrievalSelectHint')" />
        </div>
      </div>
    </div>
  </Page>
</template>
