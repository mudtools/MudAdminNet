<script setup lang="ts">
import type { PreviewRuntime } from '../composables/use-preview-model';
import type { FlowDocument } from '../model/types';

import { computed, ref } from 'vue';

import { CheckOutlined, UserOutlined } from '@antdv-next/icons';
import { Button, Tag } from 'antdv-next';

import { documentProgress } from '../composables/use-preview-model';
import { permissionSummary } from '../model/summary';
import PreviewStepList from './PreviewStepList.vue';

defineOptions({ name: 'FlowPreviewList' });

const props = withDefaults(
  defineProps<{
    document: FlowDocument;
    runtime?: PreviewRuntime;
    statusText?: string;
    title?: string;
  }>(),
  { runtime: undefined, statusText: '', title: '' },
);

const expanded = ref(true);

const progress = computed(() => {
  if (!props.runtime) return null;
  return documentProgress(props.document.steps, props.runtime);
});

const applicantSummary = computed(() =>
  permissionSummary(props.document.applicant.permissionFlag),
);

const statusLabel = computed(() => {
  if (props.statusText) return props.statusText;
  return props.document.isPublish === 1 ? '已发布' : '未发布';
});
</script>

<template>
  <div class="flex flex-col gap-3">
    <div class="flex flex-wrap items-center gap-2">
      <h3 class="text-base font-semibold">
        {{ title || document.flowName || '未命名流程' }}
      </h3>
      <Tag :color="statusLabel === '已发布' ? 'green' : 'default'">
        {{ statusLabel }}
      </Tag>
      <span v-if="progress" class="text-muted-foreground text-xs">
        {{ progress.done }}/{{ progress.total }} 已完成
      </span>
      <div class="flex-1" />
      <Button type="text" size="small" @click="expanded = !expanded">
        {{ expanded ? '收起全部' : '展开全部' }}
      </Button>
    </div>

    <div class="max-h-[70vh] overflow-y-auto pr-1">
      <div
        class="bg-card flex items-center gap-2 rounded-lg border border-emerald-200 px-3 py-2"
      >
        <span
          class="flex size-7 items-center justify-center rounded-full bg-emerald-500/10 text-emerald-600"
        >
          <UserOutlined class="text-xs" />
        </span>
        <span class="text-sm font-medium">
          {{ document.applicant.name || '发起人' }}
        </span>
        <span class="text-muted-foreground truncate text-xs">
          {{ applicantSummary }}
        </span>
      </div>
      <div class="bg-border mx-auto h-4 w-px" />
      <PreviewStepList
        :expanded="expanded"
        :runtime="runtime"
        :steps="document.steps"
      />
      <div
        class="bg-muted/40 text-muted-foreground flex items-center justify-center gap-1 rounded-lg border border-dashed py-2 text-xs"
      >
        <CheckOutlined />
        流程结束
      </div>
    </div>
  </div>
</template>
