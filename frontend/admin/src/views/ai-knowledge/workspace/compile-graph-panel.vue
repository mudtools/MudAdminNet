<script setup lang="ts">
import type {
  AiKnowledgeCompileSettingsVo,
  AiKnowledgeGraphSummaryVo,
} from '@/api/ai/knowledge/model';

import type { CompileTriState } from './utils/compile-settings';

import { computed, ref, watch } from 'vue';
import { useRouter } from 'vue-router';

import {
  aiKnowledgeCompileSettings,
  aiKnowledgeGraphSummary,
  aiKnowledgeUpdateCompileSettings,
} from '@/api/ai/knowledge';
import { useAccess } from '@/components/access';
import { useMudI18n } from '@mud/ui/locales';
import { Button, message, Segmented, Spin, Tag, Tooltip } from 'antdv-next';

import {
  compileSwitchSummaryItems,
  compileTriStatePayload,
  resolveCompileTriState,
} from './utils/compile-settings';

defineOptions({ name: 'AiKnowledgeCompileGraphPanel' });

const props = defineProps<{
  knowledgeId: string;
  /** 摘要计数变化时自增，驱动面板跟随轮询刷新 */
  refreshToken: number;
}>();

const emit = defineEmits<{ changed: [] }>();

const { t } = useMudI18n();
const { hasAccessByCodes } = useAccess();
const router = useRouter();

function goBenefit() {
  void router.push('/ai-ops/eval');
}

// 行级 EditBit 由后端再次校验；这里只控制可编辑态展示
const canEdit = computed(() => hasAccessByCodes(['ai:knowledge:edit']));

const settings = ref<AiKnowledgeCompileSettingsVo | null>(null);
const summary = ref<AiKnowledgeGraphSummaryVo | null>(null);
const draftCompile = ref<CompileTriState>('inherit');
const draftGraph = ref<CompileTriState>('inherit');
const draftOntology = ref<CompileTriState>('inherit');
const draftClaims = ref<CompileTriState>('inherit');
const loading = ref(false);
const saving = ref(false);
/** 设置区默认折叠为一行摘要：低频写操作不占首屏高度，需要时再展开编辑 */
const settingsOpen = ref(false);
const summaryOpen = ref(false);

/**
 * 供外层「去开启」入口一步到位：有编辑权限才展开，避免无权限用户点开只读表单
 */
function openSettings() {
  if (!canEdit.value) {
    return false;
  }
  settingsOpen.value = true;
  return true;
}

defineExpose({ openSettings });

/** 三态文案选项：四个开关共用，保证「跟随全局」语义一致 */
const triOptions = computed(() => [
  { label: t('pages.ai.knowledge.compileOptionInherit'), value: 'inherit' },
  { label: t('pages.ai.knowledge.compileOptionOn'), value: 'on' },
  { label: t('pages.ai.knowledge.compileOptionOff'), value: 'off' },
]);

/** 草稿相对服务端状态是否有未保存变化 */
const dirty = computed(
  () =>
    !!settings.value &&
    (draftCompile.value !==
      resolveCompileTriState(
        settings.value.compileOverridden,
        settings.value.compileEnabled,
      ) ||
      draftGraph.value !==
        resolveCompileTriState(
          settings.value.graphOverridden,
          settings.value.graphEnabled,
        ) ||
      draftOntology.value !==
        resolveCompileTriState(
          settings.value.ontologyOverridden,
          settings.value.ontologyEnabled,
        ) ||
      draftClaims.value !==
        resolveCompileTriState(
          settings.value.claimsOverridden,
          settings.value.claimsEnabled,
        )),
);

/** 主开关草稿对应的实时有效值，用于子开关禁用与摘要口径收敛 */
const masterEffective = computed(() => {
  if (!settings.value) {
    return false;
  }
  if (draftCompile.value === 'inherit') {
    return !!settings.value.globalCompileEnabled;
  }
  return draftCompile.value === 'on';
});

const masterOff = computed(() => !masterEffective.value);

/** 摘要是否处于真实执行态：必须同时满足总开关有效开启 */
const summaryActive = computed(
  () =>
    !!summary.value &&
    masterEffective.value &&
    (summary.value.graphEnabled || summary.value.ontologyEnabled),
);

const summaryTagHint = computed(() => {
  if (masterOff.value) {
    return t('pages.ai.knowledge.compileSummaryBlockedHint');
  }
  return t('pages.ai.knowledge.compileGraphDisabledHint');
});

/** 主开关当前有效值与来源，回答「为什么是开/关」 */
const masterStateText = computed(() => {
  if (!settings.value) {
    return '';
  }
  const state = masterEffective.value
    ? t('pages.ai.knowledge.compileEnabled')
    : t('pages.ai.knowledge.compileDisabled');
  const source =
    draftCompile.value === 'inherit'
      ? t('pages.ai.knowledge.compileSourceGlobal')
      : t('pages.ai.knowledge.compileSourceLibrary');
  return `${state} · ${source}`;
});

/** 折叠态摘要行：只报已保存设置的有效值，主开关附带来源，编辑未保存时不跳动 */
const effectiveSwitches = computed(() =>
  compileSwitchSummaryItems(settings.value),
);

async function load(silent = false) {
  if (!silent) {
    loading.value = true;
  }
  try {
    const [currentSettings, currentSummary] = await Promise.all([
      aiKnowledgeCompileSettings(props.knowledgeId),
      aiKnowledgeGraphSummary(props.knowledgeId),
    ]);
    settings.value = currentSettings;
    draftCompile.value = resolveCompileTriState(
      currentSettings.compileOverridden,
      currentSettings.compileEnabled,
    );
    draftGraph.value = resolveCompileTriState(
      currentSettings.graphOverridden,
      currentSettings.graphEnabled,
    );
    draftOntology.value = resolveCompileTriState(
      currentSettings.ontologyOverridden,
      currentSettings.ontologyEnabled,
    );
    draftClaims.value = resolveCompileTriState(
      currentSettings.claimsOverridden,
      currentSettings.claimsEnabled,
    );
    summary.value = currentSummary;
  } catch {
    // 瞬时失败保留上一次快照，避免轮询抖动清空已加载卡片
  } finally {
    loading.value = false;
  }
}

watch(
  () => [props.knowledgeId, props.refreshToken],
  () => void load(true),
  { immediate: true },
);

async function save() {
  const current = settings.value;
  if (!current || saving.value) {
    return;
  }
  saving.value = true;
  try {
    const next = await aiKnowledgeUpdateCompileSettings(props.knowledgeId, {
      claimsEnabled: compileTriStatePayload(draftClaims.value),
      compileEnabled: compileTriStatePayload(draftCompile.value),
      graphEnabled: compileTriStatePayload(draftGraph.value),
      ontologyEnabled: compileTriStatePayload(draftOntology.value),
      version: current.version,
    });
    settings.value = next;
    draftCompile.value = resolveCompileTriState(
      next.compileOverridden,
      next.compileEnabled,
    );
    draftGraph.value = resolveCompileTriState(
      next.graphOverridden,
      next.graphEnabled,
    );
    draftOntology.value = resolveCompileTriState(
      next.ontologyOverridden,
      next.ontologyEnabled,
    );
    draftClaims.value = resolveCompileTriState(
      next.claimsOverridden,
      next.claimsEnabled,
    );
    message.success(t('pages.ai.knowledge.compileSettingsSaved'));
    settingsOpen.value = false;
    emit('changed');
  } catch (caught) {
    message.error(
      caught instanceof Error
        ? caught.message
        : t('pages.ai.knowledge.compileSettingsSaveFailed'),
    );
  } finally {
    saving.value = false;
  }
}
</script>

<template>
  <Spin :spinning="loading">
    <div class="flex flex-col gap-3">
      <!-- 开关区：库级覆盖（跟随全局 / 显式开启 / 显式关闭），保存即写库并触发整库重编 -->
      <div class="rounded-lg border px-3 py-2.5">
        <div class="flex flex-wrap items-center gap-2">
          <div class="text-sm font-medium">
            {{ $t('pages.ai.knowledge.compileSettingsTitle') }}
          </div>
          <Button
            v-if="!settingsOpen"
            :disabled="!canEdit"
            class="ml-auto"
            size="small"
            @click="settingsOpen = true"
          >
            {{ $t('pages.ai.knowledge.compileSettingsAdjust') }}
          </Button>
          <template v-else>
            <Button
              :disabled="!canEdit || !dirty || saving"
              :loading="saving"
              class="ml-auto"
              size="small"
              type="primary"
              @click="save"
            >
              {{ $t('pages.ai.knowledge.compileSettingsSave') }}
            </Button>
            <Button
              :disabled="saving"
              size="small"
              @click="settingsOpen = false"
            >
              {{ $t('pages.ai.knowledge.compileSettingsCollapse') }}
            </Button>
          </template>
        </div>

        <!--
          折叠态只占一行：低频设置默认收起，把首屏高度让给文档表格；
          有编辑权限时整行可点展开，省掉一次按钮点击。
        -->
        <button
          v-if="!settingsOpen"
          type="button"
          class="mt-1.5 flex flex-wrap items-center gap-x-3 gap-y-1 text-left text-xs"
          :class="canEdit ? 'cursor-pointer' : 'cursor-default'"
          @click="canEdit && (settingsOpen = true)"
        >
          <span v-for="item in effectiveSwitches" :key="item.key">
            {{ $t(item.labelKey) }} {{ $t(item.stateKey) }}
            <span v-if="item.sourceKey" class="text-muted-foreground">
              （{{ $t(item.sourceKey) }}）
            </span>
          </span>
        </button>

        <div v-else class="mt-3 flex flex-col gap-2.5">
          <div class="text-muted-foreground -mb-1 text-xs">
            {{ $t('pages.ai.knowledge.compileSettingsHint') }}
          </div>
          <div class="flex flex-wrap items-center gap-x-3 gap-y-1">
            <span class="w-16 text-xs font-medium">
              {{ $t('pages.ai.knowledge.compileSwitchMaster') }}
            </span>
            <Segmented
              v-model:value="draftCompile"
              :disabled="!canEdit || saving"
              :options="triOptions"
              size="small"
            />
            <span class="text-muted-foreground text-xs">
              {{ masterStateText }}
            </span>
          </div>
          <div class="flex flex-wrap items-center gap-x-3 gap-y-1">
            <span class="w-16 text-xs">
              {{ $t('pages.ai.knowledge.compileSwitchGraph') }}
            </span>
            <Segmented
              v-model:value="draftGraph"
              :disabled="!canEdit || saving || masterOff"
              :options="triOptions"
              size="small"
            />
          </div>
          <div class="flex flex-wrap items-center gap-x-3 gap-y-1">
            <span class="w-16 text-xs">
              {{ $t('pages.ai.knowledge.compileSwitchOntology') }}
            </span>
            <Segmented
              v-model:value="draftOntology"
              :disabled="!canEdit || saving || masterOff"
              :options="triOptions"
              size="small"
            />
          </div>
          <div class="flex flex-wrap items-center gap-x-3 gap-y-1">
            <span class="w-16 text-xs">
              {{ $t('pages.ai.knowledge.compileSwitchClaims') }}
            </span>
            <Segmented
              v-model:value="draftClaims"
              :disabled="!canEdit || saving || masterOff"
              :options="triOptions"
              size="small"
            />
          </div>
        </div>

        <div v-if="masterOff" class="mt-2 text-xs text-amber-600">
          {{ $t('pages.ai.knowledge.compileMasterDisabledHint') }}
        </div>
      </div>

      <!-- 摘要区：独立卡片；总开关关闭时明确标注计数为历史产物 -->
      <div class="rounded-lg border px-3 py-2.5">
        <div class="flex flex-wrap items-center gap-2 border-b pb-2.5">
          <span class="text-sm font-medium">
            {{ $t('pages.ai.knowledge.compileGraphTitle') }}
          </span>
          <Tooltip :title="summaryTagHint">
            <Tag :color="summaryActive ? 'success' : 'default'">
              {{
                summaryActive
                  ? $t('pages.ai.knowledge.compileGraphEnabled')
                  : $t('pages.ai.knowledge.compileGraphDisabled')
              }}
            </Tag>
          </Tooltip>
          <Button
            class="ml-auto"
            size="small"
            @click="summaryOpen = !summaryOpen"
          >
            {{
              summaryOpen
                ? $t('pages.ai.knowledge.compileGraphCountsHide')
                : $t('pages.ai.knowledge.compileGraphCountsToggle')
            }}
          </Button>
          <Tooltip :title="$t('pages.ai.knowledge.compileGraphBenefitHint')">
            <Button size="small" @click="goBenefit">
              {{ $t('pages.ai.knowledge.compileGraphBenefit') }}
            </Button>
          </Tooltip>
        </div>

        <div v-if="summaryOpen && summary" class="pt-2.5">
          <div class="flex flex-wrap items-center gap-x-5 gap-y-1.5 text-xs">
            <span class="text-muted-foreground">
              {{
                $t('pages.ai.knowledge.compileGraphDocuments', {
                  count: summary.documentCount,
                })
              }}
            </span>
            <span class="text-emerald-600">
              {{
                $t('pages.ai.knowledge.compileGraphReady', {
                  count: summary.readyCount,
                })
              }}
            </span>
            <span v-if="summary.failedCount > 0" class="text-red-500">
              {{
                $t('pages.ai.knowledge.compileGraphFailed', {
                  count: summary.failedCount,
                })
              }}
            </span>
            <span class="text-muted-foreground">·</span>
            <span>
              {{
                $t('pages.ai.knowledge.compileGraphEntities', {
                  count: summary.entityCount,
                })
              }}
            </span>
            <span>
              {{
                $t('pages.ai.knowledge.compileGraphRelations', {
                  count: summary.relationCount,
                })
              }}
            </span>
            <span>
              {{
                $t('pages.ai.knowledge.compileGraphAssertions', {
                  count: summary.assertionCount,
                })
              }}
            </span>
            <span
              v-if="summary.extractionSkippedCount > 0"
              class="text-amber-600"
            >
              {{
                $t('pages.ai.knowledge.compileGraphExtractionSkipped', {
                  count: summary.extractionSkippedCount,
                })
              }}
            </span>
          </div>
          <div v-if="masterOff" class="mt-2 text-xs text-amber-600">
            {{ $t('pages.ai.knowledge.compileSummaryBlockedHint') }}
          </div>
        </div>
        <div
          v-else-if="summaryOpen"
          class="text-muted-foreground pt-2.5 text-xs"
        >
          {{ $t('pages.ai.knowledge.compileEmpty') }}
        </div>
      </div>
    </div>
  </Spin>
</template>
