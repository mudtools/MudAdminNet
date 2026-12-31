<script setup lang="ts">
import type {
  ApprovalStep,
  FlowDocument,
  FlowStep,
  PreviewRuntime,
} from '@mud/workflow/core';

import type { AttachmentResolver, HandlerNameResolver } from './types';

import { computed, ref, watch } from 'vue';

import { CheckOutlined, UserOutlined } from '@antdv-next/icons';
import { documentProgress, permissionSummary } from '@mud/workflow/core';
import { Button, Tag } from 'antdv-next';

import { useAsyncGuard } from '../composables/async-guard.js';
import PreviewStepList from './PreviewStepList.vue';

defineOptions({ name: 'FlowPreviewList' });

const props = withDefaults(
  defineProps<{
    document: FlowDocument;
    fill?: boolean;
    resolveAttachments?: AttachmentResolver;
    resolveHandlerNames?: HandlerNameResolver;
    runtime?: PreviewRuntime;
    selectable?: boolean;
    selectedId?: null | string;
    statusText?: string;
    title?: string;
  }>(),
  {
    runtime: undefined,
    resolveAttachments: undefined,
    statusText: '',
    title: '',
    selectable: false,
    selectedId: null,
    fill: false,
  },
);

const emit = defineEmits<{ select: [step: ApprovalStep] }>();

const expanded = ref(true);

/** 办理人名称回显（权限标识 → 名称），预览与设计器保持一致 */
const nameMap = ref<Record<string, string>>({});
const guard = useAsyncGuard();

async function refreshNameMap() {
  const token = guard.next();
  nameMap.value = {};
  const flags = new Set<string>();
  for (const flag of props.document.applicant.permissionFlag ?? []) {
    if (flag) flags.add(flag);
  }
  const walk = (steps: FlowStep[]) => {
    for (const step of steps) {
      if (step.kind === 'approval') {
        for (const flag of step.permissionFlag ?? []) {
          if (flag) flags.add(flag);
        }
      } else {
        for (const branch of step.branches) walk(branch.steps);
      }
    }
  };
  walk(props.document.steps);
  if (flags.size === 0 || !props.resolveHandlerNames) return;
  try {
    const feedback = await props.resolveHandlerNames([...flags]);
    if (!guard.isCurrent(token)) return;
    const map: Record<string, string> = {};
    for (const item of feedback) {
      if (item.handlerName) {
        map[item.storageId] = item.handlerName;
      }
    }
    nameMap.value = map;
  } catch {
    // 名称回显失败时回退为原始标识，不阻断预览
  }
}

watch(
  () => props.document,
  () => {
    void refreshNameMap();
  },
  { immediate: true },
);

const progress = computed(() => {
  if (!props.runtime) return null;
  return documentProgress(props.document.steps, props.runtime);
});

const applicantSummary = computed(() =>
  permissionSummary(props.document.applicant.permissionFlag, nameMap.value),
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
      <span
        v-if="progress"
        class="text-muted-foreground text-xs"
        title="统计审批、抄送、办理、自动化与子流程节点，含所有分支"
      >
        执行节点 {{ progress.done }}/{{ progress.total }} 已完成
      </span>
      <div class="flex-1" />
      <Button type="text" size="small" @click="expanded = !expanded">
        {{ expanded ? '收起全部' : '展开全部' }}
      </Button>
    </div>

    <div
      class="overflow-y-auto pr-1"
      :class="fill ? 'min-h-0 flex-1' : 'max-h-[70vh]'"
    >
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
        :name-map="nameMap"
        :resolve-attachments="resolveAttachments"
        :runtime="runtime"
        :resolve-handler-names="resolveHandlerNames"
        :selectable="selectable"
        :selected-id="selectedId"
        :steps="document.steps"
        @select="(step: ApprovalStep) => emit('select', step)"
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
