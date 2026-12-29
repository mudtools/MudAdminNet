<!-- 流程图预览：仿钉钉竖向列表。历史 CLASSICS 定义同样按 MIMIC 结构解析，不兼容时给出明确错误 -->
<script setup lang="ts">
import type { FlowHisTaskInfo } from '@mud/contracts/workflow';
import type { FlowDocument, PreviewRuntime } from '@mud/workflow/core';
import type {
  AttachmentResolver,
  HandlerNameResolver,
} from '@mud/workflow/views';

import { onBeforeUnmount, ref, watch } from 'vue';

import { ossInfo } from '@/api/system/oss';
import { handlerFeedback, queryFlowChart } from '@/api/workflow/designer';
import { flowInfo } from '@/api/workflow/instance';
import { useI18n } from '@mud/ui/locales';
import {
  buildPreviewRuntime,
  FlowParseError,
  parseDefinition,
} from '@mud/workflow/core';
import { FlowPreviewList } from '@mud/workflow/views';
import { Alert, Spin } from 'antdv-next';
import { motion } from 'motion-v';

defineOptions({ name: 'FlowPreview' });

const props = defineProps<{
  /** 业务ID，用于运行态历史 */
  businessId?: string;
  /** 流程实例ID */
  instanceId: string;
}>();

const { t } = useI18n() as unknown as {
  t: (key: string, args?: Record<string, unknown>) => string;
};

const resolveHandlerNames: HandlerNameResolver = async (flags) =>
  handlerFeedback(flags);
const resolveAttachments: AttachmentResolver = async (fileIds) => {
  const files = await ossInfo(fileIds);
  return files.map((file) => ({ name: file.originalName, url: file.url }));
};

const loading = ref(true);
const parseError = ref('');
const mimicDocument = ref<FlowDocument | null>(null);
const mimicRuntime = ref<PreviewRuntime>();
let loadSeq = 0;

async function load() {
  const seq = ++loadSeq;
  loading.value = true;
  parseError.value = '';
  mimicDocument.value = null;
  mimicRuntime.value = undefined;
  try {
    const data = await queryFlowChart(props.instanceId);
    if (seq !== loadSeq) return;
    if (!data) {
      return;
    }
    let history: FlowHisTaskInfo[] = [];
    if (props.businessId) {
      try {
        const info = await flowInfo(props.businessId);
        if (seq !== loadSeq) return;
        history = info.list ?? [];
      } catch {
        history = [];
      }
    }
    // 设计器只剩 MIMIC：不再按 modelValue 分流，历史定义由解析器判定是否可用
    mimicDocument.value = parseDefinition(data);
    mimicRuntime.value = buildPreviewRuntime(data, history);
  } catch (error) {
    if (seq !== loadSeq) return;
    parseError.value =
      error instanceof FlowParseError
        ? error.issues
            .map((issue) =>
              issue.nodeCode
                ? `${issue.message}（${issue.nodeCode}）`
                : issue.message,
            )
            .join('；')
        : ((error as { message?: string })?.message ??
          t('pages.workflow.components.flowPreview.parseFailed'));
  } finally {
    if (seq === loadSeq) loading.value = false;
  }
}

load();
watch([() => props.instanceId, () => props.businessId], load);
onBeforeUnmount(() => {
  loadSeq++;
});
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
        :message="$t('pages.workflow.components.flowPreview.unsupported')"
        :description="parseError"
      />
    </div>
    <div
      v-else-if="mimicDocument"
      class="bg-card border-border rounded-md border p-4"
    >
      <FlowPreviewList
        :document="mimicDocument"
        :resolve-attachments="resolveAttachments"
        :resolve-handler-names="resolveHandlerNames"
        :runtime="mimicRuntime"
      />
    </div>
    <div
      v-else
      class="text-muted-foreground flex min-h-[120px] items-center justify-center text-sm opacity-60"
    >
      {{ $t('pages.workflow.components.flowPreview.noData') }}
    </div>
  </motion.div>
</template>
