<script setup lang="ts">
import type { AiKnowledgeChunkPipeline } from '@/api/ai/knowledge/model';
import type { DescriptionsProps } from 'antdv-next';

import { computed, ref } from 'vue';

import { useVbenDrawer } from '@/components';
import { useAccess } from '@/components/access';
import { formatDateTime } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import { Button, Descriptions, Empty } from 'antdv-next';

const emit = defineEmits<{ copy: [row: AiKnowledgeChunkPipeline] }>();
const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};
const { hasAccessByCodes } = useAccess();
const canManage = hasAccessByCodes(['ai:knowledge:edit']);

const pipeline = ref<AiKnowledgeChunkPipeline | null>(null);

function kindLabel(kind: null | string): string {
  return kind === 'dsl'
    ? t('pages.ai.knowledge.pipelineKindDsl')
    : t('pages.ai.knowledge.pipelineKindTemplate');
}

const detailItems = computed<DescriptionsProps['items']>(() => {
  const current = pipeline.value;
  if (!current) {
    return [];
  }
  return [
    {
      content: current.name,
      label: t('pages.ai.knowledge.pipelineDetailName'),
    },
    {
      content: kindLabel(current.kind),
      label: t('pages.ai.knowledge.pipelineDetailKind'),
    },
    {
      content: `v${current.pipelineVersion}`,
      label: t('pages.ai.knowledge.pipelineDetailVersion'),
    },
    {
      content: current.enabled
        ? t('pages.ai.knowledge.pipelineDetailStatusEnabled')
        : t('pages.ai.knowledge.pipelineDetailStatusDisabled'),
      label: t('pages.ai.knowledge.pipelineDetailStatus'),
    },
    {
      content: current.pipelineHash,
      label: t('pages.ai.knowledge.pipelineDetailHash'),
    },
    {
      content: current.createTime ? formatDateTime(current.createTime) : '-',
      label: t('pages.ai.knowledge.pipelineDetailCreateTime'),
    },
    {
      content: current.updateTime ? formatDateTime(current.updateTime) : '-',
      label: t('pages.ai.knowledge.pipelineDetailUpdateTime'),
    },
  ];
});

const configTitle = computed(() =>
  pipeline.value?.kind === 'dsl'
    ? t('pages.ai.knowledge.pipelineDetailConfigDsl')
    : t('pages.ai.knowledge.pipelineDetailConfigTemplate'),
);

const configJson = computed(() => {
  const raw =
    pipeline.value?.kind === 'dsl'
      ? pipeline.value?.dslJson
      : pipeline.value?.templateSnapshotJson;
  if (!raw) {
    return '';
  }
  try {
    return JSON.stringify(JSON.parse(raw), null, 2);
  } catch {
    return raw;
  }
});

const [BasicDrawer, drawerApi] = useVbenDrawer({
  onOpenChange(isOpen) {
    if (!isOpen) {
      pipeline.value = null;
      return null;
    }
    pipeline.value = (
      drawerApi.getData() as { pipeline: AiKnowledgeChunkPipeline }
    ).pipeline;
    return null;
  },
});
</script>

<template>
  <BasicDrawer
    :title="$t('pages.ai.knowledge.pipelineDetailTitle')"
    :width="640"
  >
    <div v-if="pipeline" class="flex flex-col gap-4">
      <Descriptions :column="1" bordered size="small" :items="detailItems" />
      <div class="min-w-0">
        <div class="mb-2 text-sm font-medium">{{ configTitle }}</div>
        <pre
          v-if="configJson"
          class="m-0 max-h-[420px] overflow-auto rounded border border-slate-200 bg-slate-50 p-3 font-mono text-xs break-all whitespace-pre-wrap"
          >{{ configJson }}</pre>
        <Empty
          v-else
          :description="$t('pages.ai.knowledge.pipelineDetailConfigMissing')"
        />
      </div>
      <Button
        v-if="canManage"
        block
        type="primary"
        @click="emit('copy', pipeline)"
      >
        {{ $t('pages.ai.knowledge.pipelineCopyAction') }}
      </Button>
    </div>
  </BasicDrawer>
</template>
