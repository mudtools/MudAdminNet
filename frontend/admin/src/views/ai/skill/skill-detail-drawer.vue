<script setup lang="ts">
import type {
  AiSkillDependencyDiagnostics,
  AiSkillMetadata,
  AiSkillVersionDetail,
} from '@/api/ai/skill/model';
import type { ID } from '@/api/common';

import { computed, defineAsyncComponent, h, ref, watch } from 'vue';
import { useRouter } from 'vue-router';

import {
  aiSkillInfo,
  aiSkillReferences,
  aiSkillRemoveVersions,
  aiSkillResourceContent,
  aiSkillRollback,
  aiSkillVersionDetail,
  aiSkillVersionDownloadUrl,
  aiSkillVersions,
} from '@/api/ai/skill';
import { downloadByUrl } from '@/utils/file/download';
import { DownloadOutlined, EditOutlined } from '@antdv-next/icons';
import { useI18n } from '@mud/ui/locales';
import { useClipboard } from '@vueuse/core';
import { Button, Drawer, Empty, Spin, Tag } from 'antdv-next';

import {
  agentVersionStatusColor,
  agentVersionStatusKey,
  diffLines,
  displayTime,
  formatBytes,
  isEmptyMetadata,
  shortSha256,
  versionSourceColor,
  versionSourceKey,
} from './helpers';

import '@antdv-next/x-markdown/themes/index.css';

const props = defineProps<{
  open: boolean;
  skillId: ID | null;
}>();

const emit = defineEmits<{
  changed: [];
  edit: [skill: NonNullable<Awaited<ReturnType<typeof aiSkillInfo>>>];
  'update:open': [value: boolean];
}>();

const XMarkdown = defineAsyncComponent(
  async () => (await import('@antdv-next/x-markdown')).XMarkdown,
);

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

const router = useRouter();
const { copy } = useClipboard({ legacy: true });

const visible = computed({
  get: () => props.open,
  set: (value: boolean) => emit('update:open', value),
});

type DetailTab = 'overview' | 'references' | 'versions';

const activeTab = ref<DetailTab>('overview');
const loading = ref(false);
const info = ref<Awaited<ReturnType<typeof aiSkillInfo>> | null>(null);
const versions = ref<Awaited<ReturnType<typeof aiSkillVersions>>>([]);
const versionsLoading = ref(false);
const overviewMetadata = ref<AiSkillMetadata | null>(null);
const overviewDependency = ref<AiSkillDependencyDiagnostics | null>(null);
const references = ref<Awaited<ReturnType<typeof aiSkillReferences>>>([]);
const referencesLoading = ref(false);
const referencesLoaded = ref(false);

const viewingVersion = ref<AiSkillVersionDetail | null>(null);
const versionDetailLoading = ref(false);
const versionViewMode = ref<'preview' | 'raw'>('preview');
const versionActionId = ref<ID | null>(null);

const compare = ref<null | {
  base: AiSkillVersionDetail;
  lines: ReturnType<typeof diffLines>;
  target: AiSkillVersionDetail;
}>(null);
const compareLoading = ref(false);

const resourcePreview = ref<null | {
  content: string;
  path: string;
}>(null);
const resourceLoadingPath = ref<null | string>(null);

const TEXT_EXTENSIONS = ['.csv', '.json', '.md', '.txt', '.yaml', '.yml'];

const latestNextVersionNo = computed(() =>
  info.value ? info.value.latestVersionNo + 1 : 1,
);

const hasOverviewMetadata = computed(
  () => !isEmptyMetadata(overviewMetadata.value),
);

function formatMetadataValues(values?: null | string[]): string {
  return values?.length ? values.join('、') : '-';
}

/** 依赖缺失提示文案；空数组表示该类别无缺失，全部为空则不展示提示块 */
function dependencyIssues(dependency?: AiSkillDependencyDiagnostics | null) {
  if (!dependency) {
    return [];
  }
  const issues: string[] = [];
  if (dependency.missingTools.length > 0) {
    issues.push(
      t('pages.ai.skill.dependencyMissingTools', {
        tools: dependency.missingTools.join('、'),
      }),
    );
  }
  if (dependency.missingPermissions.length > 0) {
    issues.push(
      t('pages.ai.skill.dependencyMissingPermissions', {
        permissions: dependency.missingPermissions.join('、'),
      }),
    );
  }
  if (dependency.unavailableMcpServers.length > 0) {
    issues.push(
      t('pages.ai.skill.dependencyUnavailableMcp', {
        servers: dependency.unavailableMcpServers.join('、'),
      }),
    );
  }
  return issues;
}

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
  loading.value = true;
  try {
    const [skill, versionList] = await Promise.all([
      aiSkillInfo(id),
      aiSkillVersions(id),
    ]);
    info.value = skill;
    versions.value = versionList ?? [];
    // 元数据随版本快照冻结，概览取最新版本详情；失败不阻断主信息展示
    try {
      const latest = await aiSkillVersionDetail(skill.latestVersionId);
      overviewMetadata.value = latest.metadata ?? null;
      overviewDependency.value = latest.dependency ?? null;
    } catch {
      overviewMetadata.value = null;
      overviewDependency.value = null;
    }
  } catch (error) {
    window.message.error(
      errorMessage(error, 'pages.ai.skill.detailsLoadFailed'),
    );
  } finally {
    loading.value = false;
  }
}

async function loadReferences() {
  const id = props.skillId;
  if (!id) {
    return;
  }
  referencesLoading.value = true;
  try {
    references.value = (await aiSkillReferences(id)) ?? [];
    referencesLoaded.value = true;
  } catch (error) {
    window.message.error(
      errorMessage(error, 'pages.ai.skill.loadReferencesFailed'),
    );
  } finally {
    referencesLoading.value = false;
  }
}

async function reload() {
  if (!props.open || !props.skillId) {
    return;
  }
  viewingVersion.value = null;
  compare.value = null;
  resourcePreview.value = null;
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
    viewingVersion.value = null;
    compare.value = null;
    resourcePreview.value = null;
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

async function toggleVersionDetail(versionId: ID) {
  if (viewingVersion.value?.id === versionId) {
    viewingVersion.value = null;
    resourcePreview.value = null;
    return;
  }
  versionDetailLoading.value = true;
  versionViewMode.value = 'preview';
  resourcePreview.value = null;
  try {
    viewingVersion.value = await aiSkillVersionDetail(versionId);
  } catch (error) {
    window.message.error(
      errorMessage(error, 'pages.ai.skill.versionDetailLoadFailed'),
    );
  } finally {
    versionDetailLoading.value = false;
  }
}

function canCompare(versionId: ID) {
  const index = versions.value.findIndex((item) => item.id === versionId);
  return index >= 0 && index < versions.value.length - 1;
}

async function compareWithPrevious(versionId: ID) {
  const index = versions.value.findIndex((item) => item.id === versionId);
  const previous = index >= 0 ? versions.value[index + 1] : undefined;
  const current = index >= 0 ? versions.value[index] : undefined;
  if (!previous || !current) {
    return;
  }
  compareLoading.value = true;
  try {
    const [previousDetail, currentDetail] = await Promise.all([
      aiSkillVersionDetail(previous.id),
      aiSkillVersionDetail(current.id),
    ]);
    compare.value = {
      base: previousDetail,
      lines: diffLines(previousDetail.content, currentDetail.content),
      target: currentDetail,
    };
  } catch (error) {
    window.message.error(
      errorMessage(error, 'pages.ai.skill.compareLoadFailed'),
    );
  } finally {
    compareLoading.value = false;
  }
}

function closeCompare() {
  compare.value = null;
}

async function copyContent() {
  await copy(viewingVersion.value?.content ?? '');
  window.message.success(t('pages.ai.skill.copied'));
}

function canPreviewResource(path: string) {
  const lower = path.toLowerCase();
  return TEXT_EXTENSIONS.some((extension) => lower.endsWith(extension));
}

async function previewResource(path: string) {
  const version = viewingVersion.value;
  if (!version) {
    return;
  }
  resourceLoadingPath.value = path;
  try {
    const result = await aiSkillResourceContent(version.id, path);
    resourcePreview.value = {
      content: result.content,
      path: result.path,
    };
  } catch (error) {
    window.message.error(errorMessage(error, 'pages.ai.skill.previewFailed'));
  } finally {
    resourceLoadingPath.value = null;
  }
}

function closeResourcePreview() {
  resourcePreview.value = null;
}

function confirmRollback(versionId: ID, versionNo: number) {
  const skill = info.value;
  if (!skill || versionActionId.value) {
    return;
  }
  window.modal.confirm({
    cancelText: t('pages.common.cancel'),
    content: t('pages.ai.skill.rollbackConfirmContent', {
      target: versionNo,
      version: latestNextVersionNo.value,
    }),
    okText: t('pages.common.confirm'),
    okType: 'default',
    title: t('pages.ai.skill.rollbackConfirmTitle'),
    onOk: async () => {
      versionActionId.value = versionId;
      try {
        const created = await aiSkillRollback(skill.id, {
          baseVersionId: skill.latestVersionId,
          targetVersionId: versionId,
        });
        window.message.success(
          t('pages.ai.skill.rollbackSuccess', { version: created.versionNo }),
        );
        await loadBase();
        viewingVersion.value = created;
        versionViewMode.value = 'preview';
        compare.value = null;
        resourcePreview.value = null;
        emit('changed');
      } catch (error) {
        window.message.error(
          errorMessage(error, 'pages.ai.skill.rollbackFailed'),
        );
      } finally {
        versionActionId.value = null;
      }
    },
  });
}

function confirmDeleteVersion(versionId: ID, versionNo: number) {
  const skill = info.value;
  if (!skill || versionActionId.value) {
    return;
  }
  window.modal.confirm({
    cancelText: t('pages.common.cancel'),
    content: t('pages.ai.skill.deleteVersionConfirmContent', {
      version: versionNo,
    }),
    okText: t('pages.common.delete'),
    okType: 'danger',
    title: t('pages.ai.skill.deleteVersionConfirmTitle'),
    onOk: async () => {
      versionActionId.value = versionId;
      try {
        await aiSkillRemoveVersions([versionId]);
        window.message.success(
          t('pages.ai.skill.deleteVersionSuccess', { version: versionNo }),
        );
        if (viewingVersion.value?.id === versionId) {
          viewingVersion.value = null;
        }
        if (
          compare.value?.base.id === versionId ||
          compare.value?.target.id === versionId
        ) {
          compare.value = null;
        }
        await loadBase();
        emit('changed');
      } catch (error) {
        window.message.error(
          errorMessage(error, 'pages.ai.skill.deleteVersionFailed'),
        );
      } finally {
        versionActionId.value = null;
      }
    },
  });
}

function jumpToAgent(reference: (typeof references.value)[number]) {
  visible.value = false;
  void router.push({
    path: '/ai/agent',
    query: {
      agentId: String(reference.agentId),
      agentName: reference.agentName,
    },
  });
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

        <!-- 概览 -->
        <div v-if="activeTab === 'overview'" class="flex flex-col gap-3">
          <div class="text-muted-foreground">{{ info.description }}</div>

          <div
            v-if="hasOverviewMetadata && overviewMetadata"
            class="flex flex-col gap-2 rounded border p-3"
          >
            <span class="font-medium">
              {{ $t('pages.ai.skill.metaTitle') }}
            </span>
            <dl class="grid grid-cols-1 gap-x-4 gap-y-2 text-xs md:grid-cols-2">
              <div v-if="overviewMetadata.version">
                <dt class="text-muted-foreground">
                  {{ $t('pages.ai.skill.metaVersion') }}
                </dt>
                <dd class="font-mono">{{ overviewMetadata.version }}</dd>
              </div>
              <div v-if="overviewMetadata.priority !== 0">
                <dt class="text-muted-foreground">
                  {{ $t('pages.ai.skill.metaPriority') }}
                </dt>
                <dd>{{ overviewMetadata.priority }}</dd>
              </div>
              <div v-if="overviewMetadata.tags.length">
                <dt class="text-muted-foreground">
                  {{ $t('pages.ai.skill.metaTags') }}
                </dt>
                <dd class="flex flex-wrap gap-1">
                  <Tag
                    v-for="tag in overviewMetadata.tags"
                    :key="tag"
                    color="cyan"
                  >
                    {{ tag }}
                  </Tag>
                </dd>
              </div>
              <div v-if="overviewMetadata.intents.length">
                <dt class="text-muted-foreground">
                  {{ $t('pages.ai.skill.metaIntents') }}
                </dt>
                <dd class="flex flex-wrap gap-1">
                  <Tag
                    v-for="intent in overviewMetadata.intents"
                    :key="intent"
                    color="geekblue"
                  >
                    {{ intent }}
                  </Tag>
                </dd>
              </div>
              <div v-if="overviewMetadata.boundTools.length">
                <dt class="text-muted-foreground">
                  {{ $t('pages.ai.skill.metaBoundTools') }}
                </dt>
                <dd class="font-mono">
                  {{ formatMetadataValues(overviewMetadata.boundTools) }}
                </dd>
              </div>
              <div v-if="overviewMetadata.requiredPermissions.length">
                <dt class="text-muted-foreground">
                  {{ $t('pages.ai.skill.metaRequiredPermissions') }}
                </dt>
                <dd class="font-mono">
                  {{
                    formatMetadataValues(overviewMetadata.requiredPermissions)
                  }}
                </dd>
              </div>
              <div v-if="overviewMetadata.mcpServerIds.length">
                <dt class="text-muted-foreground">
                  {{ $t('pages.ai.skill.metaMcpServerIds') }}
                </dt>
                <dd class="font-mono">
                  {{ formatMetadataValues(overviewMetadata.mcpServerIds) }}
                </dd>
                <dd class="text-muted-foreground text-xs">
                  {{ $t('pages.ai.skill.metaMcpHint') }}
                </dd>
              </div>
              <div v-if="overviewMetadata.variables.length">
                <dt class="text-muted-foreground">
                  {{ $t('pages.ai.skill.metaVariables') }}
                </dt>
                <dd class="font-mono">
                  {{ formatMetadataValues(overviewMetadata.variables) }}
                </dd>
              </div>
            </dl>
            <div
              v-if="dependencyIssues(overviewDependency).length > 0"
              class="flex flex-col gap-1 rounded border border-amber-300 bg-amber-500/10 p-2 text-xs text-amber-700"
            >
              <span class="font-medium">
                {{ $t('pages.ai.skill.dependencyMissingTitle') }}
              </span>
              <span
                v-for="(issue, index) in dependencyIssues(overviewDependency)"
                :key="index"
              >
                · {{ issue }}
              </span>
            </div>
          </div>
          <div v-else class="text-muted-foreground text-xs">
            {{ $t('pages.ai.skill.metaEmpty') }}
          </div>

          <dl class="grid grid-cols-2 gap-x-6 gap-y-3 text-xs md:grid-cols-3">
            <div>
              <dt class="text-muted-foreground">
                {{ $t('pages.ai.skill.overviewVersion') }}
              </dt>
              <dd>v{{ info.latestVersionNo }}</dd>
            </div>
            <div>
              <dt class="text-muted-foreground">
                {{ $t('pages.ai.skill.overviewVersionCount') }}
              </dt>
              <dd>{{ info.versionCount }}</dd>
            </div>
            <div>
              <dt class="text-muted-foreground">
                {{ $t('pages.ai.skill.overviewReferences') }}
              </dt>
              <dd>{{ info.activeReferenceCount }}</dd>
            </div>
            <div>
              <dt class="text-muted-foreground">
                {{ $t('pages.ai.skill.overviewResources') }}
              </dt>
              <dd>{{ info.resourceCount }}</dd>
            </div>
            <div>
              <dt class="text-muted-foreground">
                {{ $t('pages.ai.skill.overviewSize') }}
              </dt>
              <dd>{{ formatBytes(info.sizeBytes) }}</dd>
            </div>
            <div>
              <dt class="text-muted-foreground">
                {{ $t('pages.ai.skill.overviewCreateTime') }}
              </dt>
              <dd>{{ displayTime(null, info.createTime) }}</dd>
            </div>
            <div>
              <dt class="text-muted-foreground">
                {{ $t('pages.ai.skill.overviewUpdateTime') }}
              </dt>
              <dd>{{ displayTime(info.updateTime, info.createTime) }}</dd>
            </div>
            <div class="col-span-2 md:col-span-3">
              <dt class="text-muted-foreground">
                {{ $t('pages.ai.skill.overviewSha256') }}
              </dt>
              <dd class="font-mono break-all">{{ info.sha256 }}</dd>
            </div>
            <div v-if="info.remark" class="col-span-2 md:col-span-3">
              <dt class="text-muted-foreground">
                {{ $t('pages.ai.skill.overviewRemark') }}
              </dt>
              <dd>{{ info.remark }}</dd>
            </div>
          </dl>
        </div>

        <!-- 版本历史 -->
        <div v-else-if="activeTab === 'versions'" class="flex flex-col gap-3">
          <div v-if="versionsLoading" class="py-6 text-center">
            <Spin :spinning="true" />
          </div>
          <template v-else>
            <div
              v-for="version in versions"
              :key="version.id"
              class="version-row flex flex-col gap-2 rounded border p-3"
            >
              <div class="flex flex-wrap items-center gap-2">
                <span class="font-mono font-medium"
                  >v{{ version.versionNo }}</span
                >
                <Tag v-if="version.isLatest" color="blue">
                  {{ $t('pages.ai.skill.versionLatest') }}
                </Tag>
                <Tag :color="versionSourceColor[version.source]">
                  {{ $t(versionSourceKey[version.source]) }}
                </Tag>
                <span class="text-muted-foreground text-xs">
                  {{ shortSha256(version.sha256) }} ·
                  {{ formatBytes(version.sizeBytes) }} ·
                  {{
                    $t('pages.ai.skill.versionResourceCount', {
                      count: version.resourceCount,
                    })
                  }}
                  ·
                  {{
                    $t('pages.ai.skill.versionReferenceCount', {
                      count: version.activeReferenceCount,
                    })
                  }}
                </span>
                <span class="flex-1" />
                <span class="text-muted-foreground text-xs">
                  {{ displayTime(null, version.createTime) }}
                </span>
              </div>
              <div
                class="text-muted-foreground flex flex-wrap gap-x-4 gap-y-1 text-xs"
              >
                <span>{{ version.description }}</span>
                <span v-if="version.remark">
                  {{ $t('pages.ai.skill.overviewRemark') }}：{{
                    version.remark
                  }}
                </span>
                <span v-if="version.createBy">
                  {{ $t('pages.ai.skill.versionCreator') }}：{{
                    version.createBy
                  }}
                </span>
              </div>
              <div class="flex flex-wrap items-center gap-2">
                <Button
                  v-access:code="['ai:skill:list']"
                  :loading="
                    versionDetailLoading && viewingVersion?.id === version.id
                  "
                  size="small"
                  @click="toggleVersionDetail(version.id)"
                >
                  {{ $t('pages.ai.skill.actionView') }}
                </Button>
                <Button
                  v-access:code="['ai:skill:list']"
                  :disabled="!canCompare(version.id) || compareLoading"
                  size="small"
                  @click="compareWithPrevious(version.id)"
                >
                  {{ $t('pages.ai.skill.actionCompare') }}
                </Button>
                <Button
                  v-access:code="['ai:skill:manage']"
                  :disabled="version.isLatest || versionActionId === version.id"
                  :loading="versionActionId === version.id"
                  size="small"
                  @click="confirmRollback(version.id, version.versionNo)"
                >
                  {{ $t('pages.ai.skill.actionRollback') }}
                </Button>
                <Button
                  v-access:code="['ai:skill:list']"
                  size="small"
                  @click="downloadVersion(version.id, version.versionNo)"
                >
                  {{ $t('pages.ai.skill.actionDownload') }}
                </Button>
                <Button
                  v-access:code="['ai:skill:manage']"
                  danger
                  :disabled="
                    version.isLatest ||
                    version.activeReferenceCount > 0 ||
                    versionActionId === version.id
                  "
                  :loading="versionActionId === version.id"
                  size="small"
                  :title="
                    version.isLatest
                      ? $t('pages.ai.skill.deleteVersionLatestHint')
                      : version.activeReferenceCount > 0
                        ? $t('pages.ai.skill.deleteVersionReferencedHint')
                        : undefined
                  "
                  @click="confirmDeleteVersion(version.id, version.versionNo)"
                >
                  {{ $t('pages.ai.skill.actionDelete') }}
                </Button>
                <span
                  v-if="version.isLatest"
                  class="text-muted-foreground text-xs"
                >
                  {{ $t('pages.ai.skill.deleteVersionLatestHint') }}
                </span>
                <span
                  v-else-if="version.activeReferenceCount > 0"
                  class="text-muted-foreground text-xs"
                >
                  {{ $t('pages.ai.skill.deleteVersionReferencedHint') }}
                </span>
              </div>
            </div>
            <Empty
              v-if="versions.length === 0"
              :description="$t('pages.ai.skill.versionsEmpty')"
            />

            <!-- 版本正文与资源 -->
            <div
              v-if="viewingVersion"
              class="version-detail flex flex-col gap-3 rounded border p-3"
            >
              <div class="flex flex-wrap items-center gap-2">
                <span class="font-medium">
                  {{
                    $t('pages.ai.skill.versionDetailTitle', {
                      version: viewingVersion.versionNo,
                    })
                  }}
                </span>
                <Tag :color="versionSourceColor[viewingVersion.source]">
                  {{ $t(versionSourceKey[viewingVersion.source]) }}
                </Tag>
                <Tag v-if="viewingVersion.isLatest" color="blue">
                  {{ $t('pages.ai.skill.versionLatest') }}
                </Tag>
                <span class="flex-1" />
                <Button
                  size="small"
                  @click="
                    versionViewMode =
                      versionViewMode === 'preview' ? 'raw' : 'preview'
                  "
                >
                  {{
                    versionViewMode === 'preview'
                      ? $t('pages.ai.skill.viewRaw')
                      : $t('pages.ai.skill.viewPreview')
                  }}
                </Button>
                <Button size="small" @click="copyContent">
                  {{ $t('pages.ai.skill.copyContent') }}
                </Button>
              </div>
              <div class="text-muted-foreground text-xs">
                {{ viewingVersion.description }}
                <span v-if="viewingVersion.remark">
                  · {{ viewingVersion.remark }}
                </span>
              </div>
              <div
                v-if="dependencyIssues(viewingVersion.dependency).length > 0"
                class="flex flex-col gap-1 rounded border border-amber-300 bg-amber-500/10 p-2 text-xs text-amber-700"
              >
                <span class="font-medium">
                  {{ $t('pages.ai.skill.dependencyMissingTitle') }}
                </span>
                <span
                  v-for="(issue, index) in dependencyIssues(
                    viewingVersion.dependency,
                  )"
                  :key="index"
                >
                  · {{ issue }}
                </span>
              </div>
              <div
                v-if="versionViewMode === 'preview'"
                class="x-markdown-light max-h-[40vh] overflow-auto rounded border p-3 text-sm"
              >
                <XMarkdown
                  :content="viewingVersion.content"
                  class="x-markdown-light"
                />
              </div>
              <pre
                v-else
                class="version-raw max-h-[40vh] overflow-auto rounded border p-3 font-mono text-xs whitespace-pre-wrap"
                >{{ viewingVersion.content }}</pre>

              <div class="flex flex-col gap-2">
                <div class="font-medium">
                  {{ $t('pages.ai.skill.tabResources') }}
                </div>
                <table
                  v-if="viewingVersion.resourceDetails.length"
                  class="w-full text-left text-xs"
                >
                  <thead class="text-muted-foreground">
                    <tr>
                      <th class="py-1 pr-3 font-normal">
                        {{ $t('pages.ai.skill.resourcePath') }}
                      </th>
                      <th class="py-1 pr-3 font-normal">
                        {{ $t('pages.ai.skill.resourceBytes') }}
                      </th>
                      <th class="py-1 pr-3 font-normal">
                        {{ $t('pages.ai.skill.resourceSummary') }}
                      </th>
                      <th class="py-1 font-normal">
                        {{ $t('pages.common.action') }}
                      </th>
                    </tr>
                  </thead>
                  <tbody>
                    <tr
                      v-for="resource in viewingVersion.resourceDetails"
                      :key="resource.path"
                      class="border-t"
                    >
                      <td class="py-1 pr-3 font-mono">{{ resource.path }}</td>
                      <td class="py-1 pr-3">
                        {{ formatBytes(resource.bytes) }}
                      </td>
                      <td class="text-muted-foreground py-1 pr-3">
                        {{ resource.summary || '-' }}
                      </td>
                      <td class="py-1">
                        <Button
                          v-access:code="['ai:skill:list']"
                          :disabled="
                            !canPreviewResource(resource.path) ||
                            resourceLoadingPath === resource.path
                          "
                          :loading="resourceLoadingPath === resource.path"
                          size="small"
                          :title="
                            canPreviewResource(resource.path)
                              ? undefined
                              : $t('pages.ai.skill.previewUnsupported')
                          "
                          @click="previewResource(resource.path)"
                        >
                          {{ $t('pages.common.preview') }}
                        </Button>
                      </td>
                    </tr>
                  </tbody>
                </table>
                <Empty
                  v-else
                  :description="$t('pages.ai.skill.resourcesEmpty')"
                />
                <div
                  v-if="resourcePreview"
                  class="resource-preview rounded border p-3"
                >
                  <div class="mb-2 flex items-center gap-2">
                    <span class="font-mono text-xs">
                      {{ resourcePreview.path }}
                    </span>
                    <span class="flex-1" />
                    <Button size="small" @click="closeResourcePreview">
                      {{ $t('pages.ai.skill.closePreview') }}
                    </Button>
                  </div>
                  <pre
                    class="max-h-[30vh] overflow-auto font-mono text-xs whitespace-pre-wrap"
                    >{{ resourcePreview.content }}</pre>
                </div>
              </div>
            </div>

            <!-- 版本对比 -->
            <div
              v-if="compare"
              class="compare-panel flex flex-col gap-2 rounded border p-3"
            >
              <div class="flex items-center gap-2">
                <span class="font-medium">
                  {{
                    $t('pages.ai.skill.compareTitle', {
                      base: compare.base.versionNo,
                      target: compare.target.versionNo,
                    })
                  }}
                </span>
                <span class="flex-1" />
                <Button size="small" @click="closeCompare">
                  {{ $t('pages.ai.skill.compareClose') }}
                </Button>
              </div>
              <div class="text-muted-foreground flex gap-4 text-xs">
                <span>{{ $t('pages.ai.skill.compareLegendSame') }}</span>
                <span class="text-green-600">
                  {{ $t('pages.ai.skill.compareLegendAdd') }}
                </span>
                <span class="text-red-600">
                  {{ $t('pages.ai.skill.compareLegendRemove') }}
                </span>
              </div>
              <div
                class="max-h-[40vh] overflow-auto rounded border p-2 font-mono text-xs"
              >
                <div
                  v-for="(line, lineIndex) in compare.lines"
                  :key="lineIndex"
                  class="whitespace-pre-wrap"
                  :class="{
                    'diff-add bg-green-500/10 text-green-700':
                      line.type === 'add',
                    'diff-remove bg-red-500/10 text-red-700':
                      line.type === 'remove',
                    'diff-same text-muted-foreground': line.type === 'same',
                  }"
                >
                  {{
                    line.type === 'add'
                      ? `+ ${line.text}`
                      : line.type === 'remove'
                        ? `- ${line.text}`
                        : `  ${line.text}`
                  }}
                </div>
              </div>
            </div>
          </template>
        </div>

        <!-- 引用影响面 -->
        <div v-else class="flex flex-col gap-3">
          <div class="text-muted-foreground text-xs">
            {{ $t('pages.ai.skill.referenceArchivedHint') }}
          </div>
          <Spin :spinning="referencesLoading">
            <div v-if="references.length" class="flex flex-col gap-2">
              <div
                v-for="reference in references"
                :key="`${reference.agentVersionId}-${reference.skillVersionId}`"
                class="reference-row flex flex-wrap items-center gap-2 rounded border p-2"
              >
                <span class="font-medium">{{ reference.agentName }}</span>
                <span
                  v-if="reference.agentKey"
                  class="text-muted-foreground font-mono text-xs"
                >
                  {{ reference.agentKey }}
                </span>
                <span class="text-muted-foreground text-xs">
                  {{ $t('pages.ai.skill.referenceAgentVersion') }} v{{
                    reference.agentVersionNo
                  }}
                </span>
                <Tag
                  :color="agentVersionStatusColor(reference.agentVersionStatus)"
                >
                  {{ $t(agentVersionStatusKey(reference.agentVersionStatus)) }}
                </Tag>
                <Tag color="purple">
                  {{ $t('pages.ai.skill.referenceSkillVersion') }} v{{
                    reference.skillVersionNo
                  }}
                </Tag>
                <span class="flex-1" />
                <Button
                  v-access:code="['ai:skill:list']"
                  size="small"
                  @click="jumpToAgent(reference)"
                >
                  {{ $t('pages.ai.skill.referenceJump') }}
                </Button>
              </div>
            </div>
            <Empty v-else :description="$t('pages.ai.skill.referencesEmpty')" />
          </Spin>
        </div>
      </div>
      <Empty
        v-else-if="!loading"
        :description="$t('pages.ai.skill.skillNotFound')"
      />
    </Spin>
  </Drawer>
</template>
