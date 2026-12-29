<script setup lang="ts">
import type {
  AiSkillDependencyDiagnostics,
  AiSkillMetadata,
} from '@/api/ai/skill/model';
import type { ID } from '@/api/common';

import { computed, h, ref, watch } from 'vue';
import { useRouter } from 'vue-router';

import {
  aiSkillInfo,
  aiSkillReferences,
  aiSkillVersionDetail,
  aiSkillVersionDownloadUrl,
  aiSkillVersions,
} from '@/api/ai/skill';
import { downloadByUrl } from '@/utils/file/download';
import { DownloadOutlined, EditOutlined } from '@antdv-next/icons';
import { useI18n } from '@mud/ui/locales';
import { Button, Drawer, Empty, Spin, Tag } from 'antdv-next';

import SkillOverviewTab from './skill-overview-tab.vue';
import SkillReferencesTab from './skill-references-tab.vue';
import SkillVersionsTab from './skill-versions-tab.vue';

type SkillInfo = Awaited<ReturnType<typeof aiSkillInfo>>;
type SkillReference = Awaited<ReturnType<typeof aiSkillReferences>>[number];

const props = defineProps<{
  open: boolean;
  skillId: ID | null;
}>();

const emit = defineEmits<{
  changed: [];
  edit: [skill: SkillInfo];
  'update:open': [value: boolean];
}>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

const router = useRouter();

const visible = computed({
  get: () => props.open,
  set: (value: boolean) => emit('update:open', value),
});

type DetailTab = 'overview' | 'references' | 'versions';

const activeTab = ref<DetailTab>('overview');
const loading = ref(false);
const info = ref<null | SkillInfo>(null);
const versions = ref<Awaited<ReturnType<typeof aiSkillVersions>>>([]);
const overviewMetadata = ref<AiSkillMetadata | null>(null);
const overviewDependency = ref<AiSkillDependencyDiagnostics | null>(null);
const references = ref<Awaited<ReturnType<typeof aiSkillReferences>>>([]);
const referencesLoading = ref(false);
const referencesLoaded = ref(false);
/** 递增即强制重建版本子组件，用于 reload / 切换技能时清空其内部预览与对比状态 */
const versionsResetKey = ref(0);

/** 请求序号：快速切换技能或重复打开时丢弃过期响应，避免旧技能数据覆盖新技能 */
let baseRequestSeq = 0;
let referencesRequestSeq = 0;

function errorMessage(error: unknown, fallbackKey: string) {
  return error instanceof Error && error.message
    ? error.message
    : t(fallbackKey);
}

async function loadBase() {
  const id = props.skillId;
  if (!id) {
    return;
  }
  const seq = ++baseRequestSeq;
  loading.value = true;
  try {
    const [skill, versionList] = await Promise.all([
      aiSkillInfo(id),
      aiSkillVersions(id),
    ]);
    if (seq !== baseRequestSeq) {
      return;
    }
    info.value = skill;
    versions.value = versionList ?? [];
    // 元数据随版本快照冻结，概览取最新版本详情；失败不阻断主信息展示
    try {
      const latest = await aiSkillVersionDetail(skill.latestVersionId);
      if (seq !== baseRequestSeq) {
        return;
      }
      overviewMetadata.value = latest.metadata ?? null;
      overviewDependency.value = latest.dependency ?? null;
    } catch {
      if (seq === baseRequestSeq) {
        overviewMetadata.value = null;
        overviewDependency.value = null;
      }
    }
  } catch (error) {
    if (seq === baseRequestSeq) {
      window.message.error(
        errorMessage(error, 'pages.ai.skill.detailsLoadFailed'),
      );
    }
  } finally {
    if (seq === baseRequestSeq) {
      loading.value = false;
    }
  }
}

async function loadReferences() {
  const id = props.skillId;
  if (!id) {
    return;
  }
  const seq = ++referencesRequestSeq;
  referencesLoading.value = true;
  try {
    const rows = await aiSkillReferences(id);
    if (seq !== referencesRequestSeq) {
      return;
    }
    references.value = rows ?? [];
    referencesLoaded.value = true;
  } catch (error) {
    if (seq === referencesRequestSeq) {
      window.message.error(
        errorMessage(error, 'pages.ai.skill.loadReferencesFailed'),
      );
    }
  } finally {
    if (seq === referencesRequestSeq) {
      referencesLoading.value = false;
    }
  }
}

async function reload() {
  if (!props.open || !props.skillId) {
    return;
  }
  versionsResetKey.value += 1;
  await loadBase();
  if (activeTab.value === 'references') {
    await loadReferences();
  }
}

defineExpose({ reload });

watch(
  () => [props.open, props.skillId] as const,
  ([open]) => {
    if (!open) {
      return;
    }
    activeTab.value = 'overview';
    info.value = null;
    versions.value = [];
    overviewMetadata.value = null;
    overviewDependency.value = null;
    references.value = [];
    referencesLoaded.value = false;
    versionsResetKey.value += 1;
    void loadBase();
  },
  { immediate: true },
);

watch(activeTab, (tab) => {
  if (
    tab === 'references' &&
    !referencesLoaded.value &&
    !referencesLoading.value
  ) {
    void loadReferences();
  }
});

function setTab(tab: DetailTab) {
  activeTab.value = tab;
}

function openEdit() {
  const skill = info.value;
  if (skill) {
    emit('edit', skill);
  }
}

async function downloadVersion(versionId: ID, versionNo: number) {
  try {
    const url = await aiSkillVersionDownloadUrl(versionId);
    downloadByUrl({
      fileName: `${info.value?.name ?? 'skill'}-v${versionNo}.zip`,
      url,
    });
  } catch (error) {
    window.message.error(errorMessage(error, 'pages.ai.skill.downloadFailed'));
  }
}

function jumpToAgent(reference: SkillReference) {
  visible.value = false;
  void router.push({
    path: '/ai/agent',
    query: {
      agentId: String(reference.agentId),
      agentName: reference.agentName,
    },
  });
}

/** 版本子组件回滚/删除后：刷新基础信息并对外抛出变更 */
async function handleVersionsChanged() {
  await loadBase();
  emit('changed');
}
</script>

<template>
  <Drawer
    v-model:open="visible"
    :title="$t('pages.ai.skill.detailTitle')"
    :width="920"
  >
    <Spin :spinning="loading">
      <div v-if="info" class="flex flex-col gap-4 text-sm">
        <div class="flex flex-wrap items-center gap-2">
          <span class="text-base font-medium">{{ info.name }}</span>
          <Tag :color="info.status === '0' ? 'green' : 'default'">
            {{
              info.status === '0'
                ? $t('pages.ai.skill.statusEnabled')
                : $t('pages.ai.skill.statusDisabled')
            }}
          </Tag>
          <Tag color="blue">v{{ info.latestVersionNo }}</Tag>
          <span class="text-muted-foreground text-xs">
            {{
              $t('pages.ai.skill.headerSummary', {
                references: info.activeReferenceCount,
                versions: info.versionCount,
              })
            }}
          </span>
          <span class="flex-1" />
          <Button
            v-access:code="['ai:skill:manage']"
            :icon="h(EditOutlined)"
            size="small"
            type="primary"
            @click="openEdit"
          >
            {{ $t('pages.ai.skill.editContentAction') }}
          </Button>
          <Button
            v-access:code="['ai:skill:list']"
            :icon="h(DownloadOutlined)"
            size="small"
            @click="downloadVersion(info.latestVersionId, info.latestVersionNo)"
          >
            {{ $t('pages.ai.skill.actionDownload') }}
          </Button>
        </div>

        <div class="flex gap-4 border-b text-xs font-medium">
          <button
            v-for="tab in ['overview', 'versions', 'references'] as DetailTab[]"
            :key="tab"
            class="border-b-2 pb-2"
            :class="
              activeTab === tab
                ? 'border-primary text-primary'
                : 'text-muted-foreground border-transparent'
            "
            @click="setTab(tab)"
          >
            {{
              $t(
                tab === 'overview'
                  ? 'pages.ai.skill.tabOverview'
                  : tab === 'versions'
                    ? 'pages.ai.skill.tabVersions'
                    : 'pages.ai.skill.tabReferences',
              )
            }}
          </button>
        </div>

        <SkillOverviewTab
          v-if="activeTab === 'overview'"
          :info="info"
          :overview-dependency="overviewDependency"
          :overview-metadata="overviewMetadata"
        />
        <SkillVersionsTab
          v-else-if="activeTab === 'versions'"
          :key="`versions-${versionsResetKey}`"
          :info="info"
          :versions="versions"
          @changed="handleVersionsChanged"
        />
        <SkillReferencesTab
          v-else
          :references="references"
          :references-loading="referencesLoading"
          @jump="jumpToAgent"
        />
      </div>
      <Empty
        v-else-if="!loading"
        :description="$t('pages.ai.skill.skillNotFound')"
      />
    </Spin>
  </Drawer>
</template>
