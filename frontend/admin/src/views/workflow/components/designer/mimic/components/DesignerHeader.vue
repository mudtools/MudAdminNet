<script setup lang="ts">
import type { FlowIssue } from '@mud/workflow/core';

import { computed } from 'vue';

import {
  ArrowLeftOutlined,
  DownloadOutlined,
  ExclamationCircleOutlined,
  EyeOutlined,
  MenuFoldOutlined,
  MenuUnfoldOutlined,
  MoreOutlined,
  RedoOutlined,
  SaveOutlined,
  UndoOutlined,
} from '@antdv-next/icons';
import { useI18n } from '@mud/ui/locales';
import { Button, Input, Popover, Tag, Tooltip } from 'antdv-next';

import VersionSelect from './VersionSelect.vue';

type DesignerTab = 'basic' | 'flow' | 'form' | 'release';

defineOptions({ name: 'DesignerHeader' });

const props = withDefaults(
  defineProps<{
    activeTab?: DesignerTab;
    canCopy?: boolean;
    canEdit?: boolean;
    canPublish?: boolean;
    canRedo?: boolean;
    canUndo?: boolean;
    currentId?: null | string;
    definitionStatus?: string;
    dirty?: boolean;
    disabled?: boolean;
    flowCode?: string;
    isPublish?: number;
    issues?: FlowIssue[];
    lastSavedAt?: Date | null;
    mobile?: boolean;
    name?: string;
    outlineCollapsed?: boolean;
    revision?: string;
    saving?: boolean;
    showOutline?: boolean;
  }>(),
  {
    name: '',
    dirty: false,
    saving: false,
    disabled: false,
    issues: () => [],
    lastSavedAt: null,
    mobile: false,
    activeTab: 'flow',
    canUndo: false,
    canRedo: false,
    canEdit: false,
    canPublish: false,
    canCopy: false,
    definitionStatus: 'draft',
    flowCode: '',
    currentId: null,
    isPublish: 0,
    revision: '0',
    showOutline: false,
    outlineCollapsed: false,
  },
);

const emit = defineEmits<{
  back: [];
  downloadJson: [];
  openPanel: [];
  openProblems: [];
  preview: [];
  publish: [];
  redo: [];
  save: [];
  simulate: [];
  toggleOutline: [];
  undo: [];
  'update:activeTab': [tab: DesignerTab];
  'update:name': [name: string];
  versionCompare: [id: string];
  versionCopy: [id: string];
  versionSelect: [id: string];
}>();

const { t } = useI18n() as unknown as {
  t: (key: string, args?: Record<string, unknown>) => string;
};

const TABS: { labelKey: string; value: DesignerTab }[] = [
  { labelKey: 'pages.workflow.mimic.designerHeader.tabBasic', value: 'basic' },
  { labelKey: 'pages.workflow.mimic.designerHeader.tabForm', value: 'form' },
  { labelKey: 'pages.workflow.mimic.designerHeader.tabFlow', value: 'flow' },
  {
    labelKey: 'pages.workflow.mimic.designerHeader.tabRelease',
    value: 'release',
  },
];

const errorCount = computed(
  () => props.issues.filter((issue) => issue.level === 'error').length,
);
const hasError = computed(() => errorCount.value > 0);
// D6：存在 error 也不置灰——点击后由设计器打开问题抽屉/引导卡给出路
const saveDisabled = computed(() => props.disabled);
const showProblem = computed(() => props.issues.length > 0);
const canPublishNow = computed(
  () =>
    props.canPublish &&
    props.canEdit &&
    props.definitionStatus !== 'published' &&
    props.definitionStatus !== 'invalid' &&
    Boolean(props.currentId),
);
const statusColor = computed(() => {
  if (props.definitionStatus === 'published' || props.isPublish === 1)
    return 'green';
  if (props.definitionStatus === 'invalid' || props.isPublish === 9)
    return 'red';
  return 'default';
});
const statusText = computed(() => {
  if (props.definitionStatus === 'published' || props.isPublish === 1)
    return t('pages.workflow.mimic.status.published');
  if (props.definitionStatus === 'invalid' || props.isPublish === 9)
    return t('pages.workflow.mimic.status.invalid');
  return t('pages.workflow.mimic.status.unpublished');
});
const showSaveState = computed(() => !props.mobile);

const saveState = computed(() => {
  if (props.saving) return t('pages.workflow.mimic.designerHeader.saving');
  if (props.dirty) return t('pages.workflow.mimic.designerHeader.dirty');
  if (props.lastSavedAt)
    return t('pages.workflow.mimic.designerHeader.savedAt', {
      time: formatTime(props.lastSavedAt),
    });
  return t('pages.workflow.mimic.designerHeader.saved');
});

function formatTime(value: Date): string {
  const pad = (num: number) => String(num).padStart(2, '0');
  return `${pad(value.getHours())}:${pad(value.getMinutes())}:${pad(
    value.getSeconds(),
  )}`;
}
</script>

<template>
  <header class="bg-card border-border flex shrink-0 flex-col border-b">
    <div class="flex flex-wrap items-center gap-2 px-3 py-2">
      <Button
        type="text"
        :aria-label="$t('pages.workflow.mimic.designerHeader.back')"
        @click="emit('back')"
      >
        <template #icon><ArrowLeftOutlined /></template>
      </Button>

      <Input
        :value="name"
        class="!w-[150px] !border-transparent !px-1 !shadow-none sm:!w-[220px]"
        :disabled="disabled"
        :placeholder="$t('pages.workflow.mimic.designerHeader.namePlaceholder')"
        @update:value="(value: string) => emit('update:name', value)"
      />
      <!-- 次要信息（状态/修订号/保存态）窄屏收起，避免把操作按钮挤到第二行 -->
      <div v-if="!mobile" class="hidden min-w-0 items-center gap-2 sm:flex">
        <Tag :color="statusColor">
          {{ statusText }}
        </Tag>
        <Tooltip
          :title="$t('pages.workflow.mimic.designerHeader.revisionTooltip')"
        >
          <span class="text-muted-foreground truncate text-xs">
            revision {{ revision }}
          </span>
        </Tooltip>
        <span
          v-if="showSaveState"
          class="text-muted-foreground truncate text-xs"
          :class="dirty ? '!text-amber-600' : ''"
        >
          {{ saveState }}
        </span>
      </div>

      <!-- 操作区整体占满剩余宽度并右对齐；放不下时横向滚动而非换行孤立「更多」 -->
      <div
        class="designer-header-actions flex min-w-0 flex-1 items-center justify-end gap-2 overflow-x-auto"
      >
        <template v-if="!mobile">
          <VersionSelect
            :can-copy="canCopy"
            :current-id="currentId"
            :flow-code="flowCode"
            @compare="(id: string) => emit('versionCompare', id)"
            @copy="(id: string) => emit('versionCopy', id)"
            @select="(id: string) => emit('versionSelect', id)"
          />
          <Tooltip
            v-if="showProblem"
            :title="
              $t('pages.workflow.mimic.designerHeader.issueTooltip', {
                count: errorCount,
              })
            "
          >
            <Button
              type="text"
              size="small"
              :danger="errorCount > 0"
              :class="errorCount === 0 ? '!text-amber-600' : ''"
              @click="emit('openProblems')"
            >
              <template #icon><ExclamationCircleOutlined /></template>
              {{
                $t('pages.workflow.mimic.designerHeader.issueCount', {
                  count: issues.length,
                })
              }}
            </Button>
          </Tooltip>
          <Tooltip :title="$t('pages.workflow.mimic.designerHeader.undo')">
            <Button
              type="text"
              size="small"
              :disabled="!canUndo"
              :aria-label="$t('pages.workflow.mimic.designerHeader.undo')"
              @click="emit('undo')"
            >
              <template #icon><UndoOutlined /></template>
            </Button>
          </Tooltip>
          <Tooltip :title="$t('pages.workflow.mimic.designerHeader.redo')">
            <Button
              type="text"
              size="small"
              :disabled="!canRedo"
              :aria-label="$t('pages.workflow.mimic.designerHeader.redo')"
              @click="emit('redo')"
            >
              <template #icon><RedoOutlined /></template>
            </Button>
          </Tooltip>
          <Tooltip
            v-if="showOutline"
            :title="
              outlineCollapsed
                ? $t('pages.workflow.mimic.designerHeader.expandOutline')
                : $t('pages.workflow.mimic.designerHeader.collapseOutline')
            "
          >
            <Button type="text" size="small" @click="emit('toggleOutline')">
              <template #icon>
                <MenuUnfoldOutlined v-if="outlineCollapsed" />
                <MenuFoldOutlined v-else />
              </template>
            </Button>
          </Tooltip>
          <Button size="small" @click="emit('preview')">
            <template #icon><EyeOutlined /></template>
            {{ $t('pages.common.preview') }}
          </Button>
          <Button size="small" @click="emit('simulate')">
            {{ $t('pages.workflow.mimic.designerHeader.simulate') }}
          </Button>
          <Button
            v-if="canPublishNow"
            type="primary"
            size="small"
            :disabled="disabled"
            @click="emit('publish')"
          >
            {{ $t('pages.workflow.mimic.designerHeader.publish') }}
          </Button>
          <Tooltip
            :title="
              hasError
                ? $t('pages.workflow.mimic.designerHeader.issueTooltip', {
                    count: errorCount,
                  })
                : undefined
            "
          >
            <Button
              size="small"
              :loading="saving"
              :disabled="saveDisabled"
              @click="emit('save')"
            >
              <template #icon><SaveOutlined /></template>
              {{ $t('pages.workflow.mimic.designerHeader.save') }}
            </Button>
          </Tooltip>
        </template>

        <Tooltip
          v-if="mobile"
          :title="
            hasError
              ? $t('pages.workflow.mimic.designerHeader.issueTooltip', {
                  count: errorCount,
                })
              : undefined
          "
        >
          <Button
            type="primary"
            size="small"
            :loading="saving"
            :disabled="saveDisabled"
            @click="emit('save')"
          >
            {{ $t('pages.workflow.mimic.designerHeader.save') }}
          </Button>
        </Tooltip>

        <Popover trigger="click" placement="bottomRight">
          <Button
            type="text"
            size="small"
            :aria-label="$t('pages.common.more')"
          >
            <template #icon><MoreOutlined /></template>
          </Button>
          <template #content>
            <div class="flex w-[200px] flex-col gap-1">
              <div v-if="mobile" class="flex flex-col gap-1 pb-1">
                <VersionSelect
                  :can-copy="canCopy"
                  :current-id="currentId"
                  :flow-code="flowCode"
                  @compare="(id: string) => emit('versionCompare', id)"
                  @copy="(id: string) => emit('versionCopy', id)"
                  @select="(id: string) => emit('versionSelect', id)"
                />
              </div>
              <Button type="text" size="small" @click="emit('openPanel')">
                {{ $t('pages.workflow.mimic.designerHeader.propertyPanel') }}
              </Button>
              <Button type="text" size="small" @click="emit('preview')">
                {{ $t('pages.workflow.mimic.designerHeader.flowPreview') }}
              </Button>
              <Button type="text" size="small" @click="emit('simulate')">
                {{ $t('pages.workflow.mimic.designerHeader.simulateRun') }}
              </Button>
              <Button
                type="text"
                size="small"
                :disabled="!canUndo"
                @click="emit('undo')"
              >
                {{ $t('pages.workflow.mimic.designerHeader.undo') }}
              </Button>
              <Button
                type="text"
                size="small"
                :disabled="!canRedo"
                @click="emit('redo')"
              >
                {{ $t('pages.workflow.mimic.designerHeader.redo') }}
              </Button>
              <Button
                v-if="showProblem"
                type="text"
                size="small"
                @click="emit('openProblems')"
              >
                {{
                  $t('pages.workflow.mimic.designerHeader.issueCount', {
                    count: issues.length,
                  })
                }}
              </Button>
              <Button
                v-if="canPublishNow"
                type="text"
                size="small"
                :disabled="disabled"
                @click="emit('publish')"
              >
                {{ $t('pages.workflow.mimic.designerHeader.publishFlow') }}
              </Button>
              <Button type="text" size="small" @click="emit('downloadJson')">
                <template #icon><DownloadOutlined /></template>
                {{ $t('pages.workflow.mimic.designerHeader.downloadJson') }}
              </Button>
            </div>
          </template>
        </Popover>
      </div>
    </div>

    <div class="flex items-center gap-1 px-3 pb-1">
      <button
        v-for="tab in TABS"
        :key="tab.value"
        type="button"
        class="rounded-t px-2 py-1 text-xs transition-colors"
        :class="
          activeTab === tab.value
            ? 'text-primary border-primary border-b-2 font-medium'
            : 'text-muted-foreground hover:text-foreground border-b-2 border-transparent'
        "
        @click="emit('update:activeTab', tab.value)"
      >
        {{ $t(tab.labelKey) }}
      </button>
    </div>
  </header>
</template>

<style scoped>
/* 顶栏操作区横向滚动时隐藏滚动条，保持单行观感 */
.designer-header-actions {
  scrollbar-width: none;
}

.designer-header-actions::-webkit-scrollbar {
  display: none;
}
</style>
