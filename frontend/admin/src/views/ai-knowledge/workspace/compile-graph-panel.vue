<script setup lang="ts">
import type {
  AiKnowledgeCompileSettingsVo,
  AiKnowledgeGraphSummaryVo,
} from '@/api/ai/knowledge/model';

import { computed, h, ref, watch } from 'vue';
import { useRouter } from 'vue-router';

import {
  aiKnowledgeCompileSettings,
  aiKnowledgeGraphSummary,
  aiKnowledgeUpdateCompileSettings,
} from '@/api/ai/knowledge';
import { useAccess } from '@/components/access';
import { ReloadOutlined } from '@antdv-next/icons';
import { useI18n } from '@mud/ui/locales';
import { Button, message, Spin, Switch, Tag, Tooltip } from 'antdv-next';

defineOptions({ name: 'AiKnowledgeCompileGraphPanel' });

const props = defineProps<{
  knowledgeId: string;
  /** 摘要计数变化时自增，驱动面板跟随轮询刷新 */
  refreshToken: number;
}>();

const emit = defineEmits<{ changed: [] }>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};
const { hasAccessByCodes } = useAccess();
const router = useRouter();

function goBenefit() {
  void router.push('/ai/eval');
}

// 行级 EditBit 由后端再次校验；这里只控制可编辑态展示
const canEdit = computed(() => hasAccessByCodes(['ai:knowledge:edit']));

const settings = ref<AiKnowledgeCompileSettingsVo | null>(null);
const summary = ref<AiKnowledgeGraphSummaryVo | null>(null);
const draftCompile = ref(false);
const draftGraph = ref(false);
const draftOntology = ref(false);
const draftClaims = ref(false);
const loading = ref(false);
const saving = ref(false);

/** 开关草稿相对服务端有效值是否有未保存变化 */
const dirty = computed(
  () =>
    !!settings.value &&
    (draftCompile.value !== (settings.value.compileEnabled ?? false) ||
      draftGraph.value !== settings.value.graphEnabled ||
      draftOntology.value !== settings.value.ontologyEnabled ||
      draftClaims.value !== (settings.value.claimsEnabled ?? false)),
);

const anyEnabled = computed(
  () =>
    !!summary.value &&
    (summary.value.graphEnabled || summary.value.ontologyEnabled),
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
    draftCompile.value = currentSettings.compileEnabled ?? false;
    draftGraph.value = currentSettings.graphEnabled;
    draftOntology.value = currentSettings.ontologyEnabled;
    draftClaims.value = currentSettings.claimsEnabled ?? false;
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
      version: current.version,
      compileEnabled: draftCompile.value,
      graphEnabled: draftGraph.value,
      ontologyEnabled: draftOntology.value,
      claimsEnabled: draftClaims.value,
    });
    settings.value = next;
    draftCompile.value = next.compileEnabled ?? false;
    draftGraph.value = next.graphEnabled;
    draftOntology.value = next.ontologyEnabled;
    draftClaims.value = next.claimsEnabled ?? false;
    message.success(t('pages.ai.knowledge.compileSettingsSaved'));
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
    <div class="flex flex-col gap-3 rounded-lg border px-3 py-2.5">
      <!-- 开关区：库级覆盖（保存即写库并触发整库重编） -->
      <div class="flex flex-wrap items-center gap-x-6 gap-y-2">
        <div class="min-w-0">
          <div class="text-sm font-medium">
            {{ $t('pages.ai.knowledge.compileSettingsTitle') }}
          </div>
          <div class="text-muted-foreground mt-0.5 text-xs">
            {{ $t('pages.ai.knowledge.compileSettingsHint') }}
          </div>
        </div>
        <div class="ml-auto flex flex-wrap items-center gap-x-5 gap-y-2">
          <label class="flex items-center gap-2 text-xs font-medium">
            <Switch
              v-model:checked="draftCompile"
              :disabled="!canEdit || saving"
              size="small"
            />
            {{ $t('pages.ai.knowledge.compileSwitchMaster') }}
            <Tag
              v-if="settings?.compileOverridden"
              color="processing"
              size="small"
            >
              {{ $t('pages.ai.knowledge.compileOverriddenTag') }}
            </Tag>
          </label>
          <label class="flex items-center gap-2 text-xs">
            <Switch
              v-model:checked="draftGraph"
              :disabled="!canEdit || saving || !draftCompile"
              size="small"
            />
            {{ $t('pages.ai.knowledge.compileSwitchGraph') }}
          </label>
          <label class="flex items-center gap-2 text-xs">
            <Switch
              v-model:checked="draftOntology"
              :disabled="!canEdit || saving || !draftCompile"
              size="small"
            />
            {{ $t('pages.ai.knowledge.compileSwitchOntology') }}
          </label>
          <label class="flex items-center gap-2 text-xs">
            <Switch
              v-model:checked="draftClaims"
              :disabled="!canEdit || saving || !draftCompile"
              size="small"
            />
            {{ $t('pages.ai.knowledge.compileSwitchClaims') }}
          </label>
          <Button
            :disabled="!canEdit || !dirty || saving"
            :loading="saving"
            size="small"
            type="primary"
            @click="save"
          >
            {{ $t('pages.ai.knowledge.compileSettingsSave') }}
          </Button>
        </div>
      </div>

      <div v-if="!draftCompile" class="text-xs text-amber-600">
        {{ $t('pages.ai.knowledge.compileMasterDisabledHint') }}
      </div>

      <!-- 摘要区：产物规模 + 就绪概况 + 抽取降级 -->
      <div class="border-t pt-2.5">
        <div class="mb-2 flex flex-wrap items-center gap-2">
          <span class="text-sm font-medium">
            {{ $t('pages.ai.knowledge.compileGraphTitle') }}
          </span>
          <Tag v-if="summary && anyEnabled" color="success">
            {{ $t('pages.ai.knowledge.compileGraphEnabled') }}
          </Tag>
          <Tooltip
            v-else
            :title="$t('pages.ai.knowledge.compileGraphDisabledHint')"
          >
            <Tag color="default">
              {{ $t('pages.ai.knowledge.compileGraphDisabled') }}
            </Tag>
          </Tooltip>
          <Tooltip :title="$t('pages.ai.knowledge.compileGraphBenefitHint')">
            <Button class="ml-auto" size="small" @click="goBenefit">
              {{ $t('pages.ai.knowledge.compileGraphBenefit') }}
            </Button>
          </Tooltip>
          <Button
            :icon="h(ReloadOutlined)"
            size="small"
            @click="() => void load()"
          >
            {{ $t('pages.ai.knowledge.compileRefresh') }}
          </Button>
        </div>

        <div
          v-if="summary"
          class="flex flex-wrap items-center gap-x-5 gap-y-1.5 text-xs"
        >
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
        <div v-else class="text-muted-foreground text-xs">
          {{ $t('pages.ai.knowledge.compileEmpty') }}
        </div>
      </div>
    </div>
  </Spin>
</template>
