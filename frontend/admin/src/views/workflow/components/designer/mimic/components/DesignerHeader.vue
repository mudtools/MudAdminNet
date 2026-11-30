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

const TABS: { label: string; value: DesignerTab }[] = [
  { label: '基础设置', value: 'basic' },
  { label: '表单设计', value: 'form' },
  { label: '流程设计', value: 'flow' },
  { label: '发布设置', value: 'release' },
];

const errorCount = computed(
  () => props.issues.filter((issue) => issue.level === 'error').length,
);
const hasError = computed(() => errorCount.value > 0);
const saveDisabled = computed(() => props.disabled || hasError.value);
const showProblem = computed(() => props.issues.length > 0);
const canPublishNow = computed(
  () =>
    props.canPublish &&
    props.canEdit &&
    props.definitionStatus !== 'published' &&
    props.definitionStatus !== 'invalid' &&
    Boolean(props.currentId),
);
const statusText = computed(() => {
  if (props.definitionStatus === 'published' || props.isPublish === 1)
    return '已发布';
  if (props.definitionStatus === 'invalid' || props.isPublish === 9)
    return '已失效';
  return '未发布';
});
const showSaveState = computed(() => !props.mobile);

const saveState = computed(() => {
  if (props.saving) return '保存中';
  if (props.dirty) return '未保存';
  if (props.lastSavedAt) return `已保存 ${formatTime(props.lastSavedAt)}`;
  return '已保存';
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
      <Button type="text" aria-label="返回" @click="emit('back')">
        <template #icon><ArrowLeftOutlined /></template>
      </Button>

      <Input
        :value="name"
        class="!w-[150px] !border-transparent !px-1 !shadow-none sm:!w-[220px]"
        :disabled="disabled"
        placeholder="流程名称"
        @update:value="(value: string) => emit('update:name', value)"
      />
      <Tag
        v-if="!mobile"
        :color="
          statusText === '已发布'
            ? 'green'
            : statusText === '已失效'
              ? 'red'
              : 'default'
        "
      >
        {{ statusText }}
      </Tag>
      <span v-if="!mobile" class="text-muted-foreground text-xs">
        revision {{ revision }}
      </span>
      <span
        v-if="showSaveState"
        class="text-muted-foreground text-xs"
        :class="dirty ? '!text-amber-600' : ''"
      >
        {{ saveState }}
      </span>
      <div class="flex-1" />

      <template v-if="!mobile">
        <VersionSelect
          :can-copy="canCopy"
          :current-id="currentId"
          :flow-code="flowCode"
          @compare="(id: string) => emit('versionCompare', id)"
          @copy="(id: string) => emit('versionCopy', id)"
          @select="(id: string) => emit('versionSelect', id)"
        />
        <Tooltip v-if="showProblem" :title="`${errorCount} 个错误，点击查看`">
          <Button
            type="text"
            size="small"
            :danger="errorCount > 0"
            :class="errorCount === 0 ? '!text-amber-600' : ''"
            @click="emit('openProblems')"
          >
            <template #icon><ExclamationCircleOutlined /></template>
            {{ issues.length }} 个问题
          </Button>
        </Tooltip>
        <Tooltip title="撤销">
          <Button
            type="text"
            size="small"
            :disabled="!canUndo"
            aria-label="撤销"
            @click="emit('undo')"
          >
            <template #icon><UndoOutlined /></template>
          </Button>
        </Tooltip>
        <Tooltip title="重做">
          <Button
            type="text"
            size="small"
            :disabled="!canRedo"
            aria-label="重做"
            @click="emit('redo')"
          >
            <template #icon><RedoOutlined /></template>
          </Button>
        </Tooltip>
        <Tooltip
          v-if="showOutline"
          :title="outlineCollapsed ? '展开大纲' : '收起大纲'"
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
          预览
        </Button>
        <Button size="small" @click="emit('simulate')">模拟</Button>
        <Button
          v-if="canPublishNow"
          type="primary"
          size="small"
          :disabled="disabled"
          @click="emit('publish')"
        >
          发布
        </Button>
        <Tooltip
          :title="
            hasError
              ? `还有 ${errorCount} 个问题未修复，点击问题查看`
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
            保存
          </Button>
        </Tooltip>
      </template>

      <Tooltip
        v-if="mobile"
        :title="
          hasError ? `还有 ${errorCount} 个问题未修复，点击问题查看` : undefined
        "
      >
        <Button
          type="primary"
          size="small"
          :loading="saving"
          :disabled="saveDisabled"
          @click="emit('save')"
        >
          保存
        </Button>
      </Tooltip>

      <Popover trigger="click" placement="bottomRight">
        <Button type="text" size="small" aria-label="更多">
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
              属性配置
            </Button>
            <Button type="text" size="small" @click="emit('preview')">
              流程预览
            </Button>
            <Button type="text" size="small" @click="emit('simulate')">
              模拟运行
            </Button>
            <Button
              type="text"
              size="small"
              :disabled="!canUndo"
              @click="emit('undo')"
            >
              撤销
            </Button>
            <Button
              type="text"
              size="small"
              :disabled="!canRedo"
              @click="emit('redo')"
            >
              重做
            </Button>
            <Button
              v-if="showProblem"
              type="text"
              size="small"
              @click="emit('openProblems')"
            >
              {{ issues.length }} 个问题
            </Button>
            <Button
              v-if="canPublishNow"
              type="text"
              size="small"
              :disabled="disabled"
              @click="emit('publish')"
            >
              发布流程
            </Button>
            <Button type="text" size="small" @click="emit('downloadJson')">
              <template #icon><DownloadOutlined /></template>
              下载 JSON
            </Button>
          </div>
        </template>
      </Popover>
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
        {{ tab.label }}
      </button>
    </div>
  </header>
</template>
