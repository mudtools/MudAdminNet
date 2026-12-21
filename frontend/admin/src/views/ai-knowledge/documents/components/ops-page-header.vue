<script setup lang="ts">
import type { AiKnowledgeOpsStatus } from '@/api/ai/knowledge/model';

import { h } from 'vue';

import { DashboardOutlined, ReloadOutlined } from '@antdv-next/icons';
import { Alert, Button } from 'antdv-next';

withDefaults(
  defineProps<{
    canRebuild?: boolean;
    rebuildLoading?: boolean;
    refreshing: boolean;
    status: AiKnowledgeOpsStatus | null;
    statusGroups: {
      fields: { labelKey: string; value: string }[];
      groupKey: string;
    }[];
    statusOpen: boolean;
  }>(),
  {
    canRebuild: false,
    rebuildLoading: false,
  },
);

const emit = defineEmits<{ rebuild: []; refresh: []; toggleStatus: [] }>();
</script>

<template>
  <!-- 头部：页面标题、运行期诊断入口与手动刷新 -->
  <div class="card-box relative shrink-0 overflow-hidden p-4">
    <div
      class="bg-primary/10 pointer-events-none absolute -top-16 -right-10 size-44 animate-pulse rounded-full blur-2xl"
    ></div>
    <span
      class="icon-[lucide--sparkles] text-primary/5 pointer-events-none absolute -right-2 -bottom-8 size-32"
    ></span>
    <div class="relative flex flex-wrap items-center justify-between gap-3">
      <div class="flex items-center gap-3">
        <div
          class="bg-primary flex-center size-10 shrink-0 rounded-lg text-white shadow-sm"
        >
          <span class="icon-[lucide--library] size-5"></span>
        </div>
        <div>
          <div class="text-[16px] font-medium">
            {{ $t('pages.ai.knowledge.opsTitle') }}
          </div>
          <div class="text-muted-foreground mt-1 text-xs">
            {{ $t('pages.ai.knowledge.opsSubtitle') }}
          </div>
        </div>
      </div>
      <div class="flex items-center gap-2">
        <Button
          v-if="canRebuild"
          :loading="rebuildLoading"
          size="small"
          @click="emit('rebuild')"
        >
          {{ $t('pages.ai.knowledge.opsRebuildAll') }}
        </Button>
        <Button
          :icon="h(DashboardOutlined)"
          size="small"
          @click="emit('toggleStatus')"
        >
          {{
            statusOpen
              ? $t('pages.ai.knowledge.opsStatusCollapse')
              : $t('pages.ai.knowledge.opsStatusToggle')
          }}
        </Button>
        <Button
          :icon="h(ReloadOutlined)"
          :loading="refreshing"
          size="small"
          @click="emit('refresh')"
        >
          {{ $t('pages.common.refresh') }}
        </Button>
      </div>
    </div>

    <Alert
      v-if="status && !status.engineAvailable"
      class="relative mt-3"
      type="warning"
      show-icon
      :message="$t('pages.ai.knowledge.opsEngineUnavailableAlert')"
    />

    <div
      v-if="statusOpen && status"
      class="border-border relative mt-3 grid gap-3 border-t pt-3 lg:grid-cols-3"
    >
      <div v-for="group in statusGroups" :key="group.groupKey">
        <div class="text-muted-foreground mb-1 text-xs font-medium">
          {{ $t(`pages.ai.knowledge.${group.groupKey}`) }}
        </div>
        <div
          v-for="field in group.fields"
          :key="field.labelKey"
          class="flex items-start justify-between gap-2 py-0.5 text-xs"
        >
          <span class="text-muted-foreground">
            {{ $t(`pages.ai.knowledge.${field.labelKey}`) }}
          </span>
          <span class="text-right break-all">{{ field.value }}</span>
        </div>
      </div>
      <div class="text-muted-foreground text-xs lg:col-span-3">
        {{ $t('pages.ai.knowledge.opsStatusRestartRequired') }}
      </div>
    </div>
  </div>
</template>
