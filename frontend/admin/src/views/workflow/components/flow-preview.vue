<!-- 流程图预览：MIMIC 竖向列表 / CLASSICS 只读画布（经典画布按需加载） -->
<script setup lang="ts">
import type { DefJson } from '@/api/workflow/designer/model';

import type { PreviewRuntime } from './designer/mimic/composables/use-preview-model';
import type { FlowDocument } from './designer/mimic/model/types';

import { defineAsyncComponent, ref, watch } from 'vue';

import { queryFlowChart } from '@/api/workflow/designer';
import { flowInfo } from '@/api/workflow/instance';
import { Alert, Spin } from 'antdv-next';
import { motion } from 'motion-v';

import { buildPreviewRuntime } from './designer/mimic/composables/use-preview-model';
import { FlowParseError, parseDefinition } from './designer/mimic/model/parse';
import FlowPreviewList from './designer/mimic/preview/FlowPreviewList.vue';

defineOptions({ name: 'FlowPreview' });

const props = defineProps<{
  /** 业务ID，用于运行态历史 */
  businessId?: string;
  /** 流程实例ID */
  instanceId: string;
}>();

const ClassicFlowPreview = defineAsyncComponent(
  () => import('./designer/classic/ClassicFlowPreview.vue'),
);

const loading = ref(true);
const isEmpty = ref(false);
const mode = ref<'classic' | 'empty' | 'mimic'>('empty');
const parseError = ref('');
const defJson = ref<DefJson | null>(null);
const mimicDocument = ref<FlowDocument | null>(null);
const mimicRuntime = ref<PreviewRuntime>();

async function loadMimic(data: DefJson) {
  try {
    const document = parseDefinition(data);
    let history: any[] = [];
    if (props.businessId) {
      try {
        const info = await flowInfo(props.businessId);
        history = info.list ?? [];
      } catch {
        history = [];
      }
    }
    mimicDocument.value = document;
    mimicRuntime.value = buildPreviewRuntime(data, history);
    mode.value = 'mimic';
  } catch (error) {
    mode.value = 'mimic';
    parseError.value =
      error instanceof FlowParseError
        ? error.issues
            .map((issue) =>
              issue.nodeCode
                ? `${issue.message}（${issue.nodeCode}）`
                : issue.message,
            )
            .join('；')
        : ((error as { message?: string })?.message ?? '流程结构解析失败');
  }
}

async function load() {
  loading.value = true;
  isEmpty.value = false;
  parseError.value = '';
  mode.value = 'empty';
  mimicDocument.value = null;
  mimicRuntime.value = undefined;
  try {
    const data = await queryFlowChart(props.instanceId);
    defJson.value = data ?? null;
    if (!data) {
      isEmpty.value = true;
      return;
    }
    if ((data.modelValue ?? '').toUpperCase() === 'MIMIC') {
      await loadMimic(data);
      return;
    }
    mode.value = 'classic';
  } catch {
    isEmpty.value = true;
  } finally {
    loading.value = false;
  }
}

load();
watch(() => props.instanceId, load);
</script>

<template>
  <motion.div
    :initial="{ opacity: 0 }"
    :animate="{ opacity: 1 }"
    :transition="{ duration: 0.5 }"
  >
    <div v-if="loading" class="flex min-h-[120px] items-center justify-center">
      <Spin />
    </div>
    <div
      v-else-if="mode === 'mimic'"
      class="bg-card border-border rounded-md border p-4"
    >
      <FlowPreviewList
        v-if="mimicDocument"
        :document="mimicDocument"
        :runtime="mimicRuntime"
      />
      <Alert
        v-else
        type="error"
        show-icon
        message="流程结构不受支持"
        :description="parseError"
      />
    </div>
    <ClassicFlowPreview
      v-else-if="mode === 'classic' && defJson"
      :def="defJson"
    />
    <div
      v-else
      class="text-muted-foreground flex min-h-[120px] items-center justify-center text-sm opacity-60"
    >
      未加载到流程图数据
    </div>
  </motion.div>
</template>
