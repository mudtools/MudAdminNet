<!-- 流程图预览：仿钉钉竖向列表。历史 CLASSICS 定义同样按 MIMIC 结构解析，不兼容时给出明确错误 -->
<script setup lang="ts">
import type { PreviewRuntime } from './designer/mimic/composables/use-preview-model';
import type { FlowDocument } from './designer/mimic/model/types';

import { ref, watch } from 'vue';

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

const loading = ref(true);
const parseError = ref('');
const mimicDocument = ref<FlowDocument | null>(null);
const mimicRuntime = ref<PreviewRuntime>();

async function load() {
  loading.value = true;
  parseError.value = '';
  mimicDocument.value = null;
  mimicRuntime.value = undefined;
  try {
    const data = await queryFlowChart(props.instanceId);
    if (!data) {
      return;
    }
    let history: any[] = [];
    if (props.businessId) {
      try {
        const info = await flowInfo(props.businessId);
        history = info.list ?? [];
      } catch {
        history = [];
      }
    }
    // 设计器只剩 MIMIC：不再按 modelValue 分流，历史定义由解析器判定是否可用
    mimicDocument.value = parseDefinition(data);
    mimicRuntime.value = buildPreviewRuntime(data, history);
  } catch (error) {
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
      v-else-if="parseError"
      class="bg-card border-border rounded-md border p-4"
    >
      <Alert
        type="error"
        show-icon
        message="流程结构不受支持"
        :description="parseError"
      />
    </div>
    <div
      v-else-if="mimicDocument"
      class="bg-card border-border rounded-md border p-4"
    >
      <FlowPreviewList :document="mimicDocument" :runtime="mimicRuntime" />
    </div>
    <div
      v-else
      class="text-muted-foreground flex min-h-[120px] items-center justify-center text-sm opacity-60"
    >
      未加载到流程图数据
    </div>
  </motion.div>
</template>
