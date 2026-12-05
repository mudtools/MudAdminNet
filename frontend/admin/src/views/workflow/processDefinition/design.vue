<script setup lang="ts">
import type { DefJson } from '@/api/workflow/designer/model';

import { computed, onMounted, ref, watch } from 'vue';
import { useRoute, useRouter } from 'vue-router';

import { workflowDefinitionInfo } from '@/api/workflow/definition';
import { handlerFeedback, queryDefById } from '@/api/workflow/designer';
import { useTabs } from '@/hooks';
import { ArrowLeftOutlined } from '@antdv-next/icons';
import { useI18n } from '@mud/ui/locales';
import { FlowParseError, parseDefinition } from '@mud/workflow/core';
import { FlowPreviewList } from '@mud/workflow/views';
import { Alert, Button, Spin, Tag } from 'antdv-next';

import SimulateDrawer from '../components/designer/mimic/components/SimulateDrawer.vue';
import MimicDesigner from '../components/designer/mimic/MimicDesigner.vue';

defineOptions({ name: 'WorkflowProcessDefinitionDesign' });

const { t } = useI18n() as unknown as {
  t: (key: string, args?: Record<string, unknown>) => string;
};

const route = useRoute();
const router = useRouter();
const { closeCurrentTab } = useTabs();
const resolveHandlerNames = async (flags: string[]) => handlerFeedback(flags);

const definitionId = ref<null | string>(
  (route.query.definitionId as string) || null,
);

const loading = ref(true);
const loadError = ref('');
const def = ref<DefJson | null>(null);
const simulateOpen = ref(false);

const previewMode = computed(
  () =>
    Boolean(definitionId.value) &&
    def.value?.isPublish !== undefined &&
    def.value.isPublish !== 0,
);

const mimicPreview = computed(() => {
  if (!def.value) return { document: null, error: '' };
  try {
    return { document: parseDefinition(def.value), error: '' };
  } catch (error) {
    if (error instanceof FlowParseError) {
      return {
        document: null,
        error: error.issues
          .map((issue) =>
            issue.nodeCode
              ? `${issue.message}（${issue.nodeCode}）`
              : issue.message,
          )
          .join('；'),
      };
    }
    return {
      document: null,
      error:
        (error as { message?: string })?.message ??
        t('pages.workflow.processDefinition.parseFailed'),
    };
  }
});

async function handleClose() {
  await closeCurrentTab();
}

// 复制版本后切换到新的定义 id，MimicDesigner 通过 key 重新挂载
function handleSaved(payload: { id: null | string }) {
  if (!payload.id || payload.id === definitionId.value) return;
  definitionId.value = payload.id;
  router.replace({ query: { ...route.query, definitionId: payload.id } });
}

async function loadDefinition() {
  const id = definitionId.value;
  if (!id) {
    loading.value = false;
    loadError.value = t('pages.workflow.processDefinition.missingId');
    return;
  }
  loading.value = true;
  loadError.value = '';
  try {
    const data = await queryDefById(id);
    if (data && data.isPublish === undefined) {
      const info = await workflowDefinitionInfo(id);
      data.isPublish = info.isPublish;
    }
    def.value = data ?? null;
  } catch (error) {
    loadError.value =
      (error as { message?: string })?.message ??
      t('pages.workflow.processDefinition.loadFailed');
  } finally {
    loading.value = false;
  }
}

async function handleOpenVersion(id: string) {
  if (!id || id === definitionId.value) return;
  definitionId.value = id;
  def.value = null;
  await router.replace({ query: { ...route.query, definitionId: id } });
  await loadDefinition();
}

watch(
  () => route.query.definitionId,
  (value) => {
    const next = (value as string) || null;
    if (!next || next === definitionId.value) return;
    definitionId.value = next;
    def.value = null;
    void loadDefinition();
  },
);

onMounted(loadDefinition);
</script>

<template>
  <div class="workflow-design-page">
    <div v-if="loading" class="flex h-full items-center justify-center">
      <Spin :tip="$t('pages.workflow.processDefinition.loading')" />
    </div>
    <div
      v-else-if="loadError"
      class="flex h-full flex-col items-start gap-3 p-4"
    >
      <Alert type="error" show-icon :message="loadError" />
      <Button @click="handleClose">{{ $t('common.back') }}</Button>
    </div>
    <template v-else-if="previewMode">
      <div class="flex h-full flex-col">
        <header
          class="bg-card border-border flex shrink-0 items-center gap-2 border-b px-3 py-2"
        >
          <Button
            type="text"
            :aria-label="$t('common.back')"
            @click="handleClose"
          >
            <template #icon><ArrowLeftOutlined /></template>
          </Button>
          <span class="text-sm font-semibold">{{
            def?.flowName || $t('pages.workflow.processDefinition.previewTitle')
          }}</span>
          <Tag color="green">
            {{ $t('pages.workflow.processDefinition.readonlyPreview') }}
          </Tag>
          <div class="flex-1" />
          <Button size="small" @click="simulateOpen = true">
            {{ $t('pages.workflow.processDefinition.simulate') }}
          </Button>
        </header>
        <div class="min-h-0 flex-1 overflow-auto p-4">
          <FlowPreviewList
            v-if="mimicPreview.document"
            :document="mimicPreview.document"
            :resolve-handler-names="resolveHandlerNames"
          />
          <Alert
            v-else
            type="error"
            show-icon
            :message="$t('pages.workflow.processDefinition.unsupported')"
            :description="mimicPreview.error"
          />
        </div>
      </div>
    </template>
    <MimicDesigner
      v-else
      :key="definitionId || 'missing'"
      :definition-id="definitionId"
      @close="handleClose"
      @open-version="handleOpenVersion"
      @saved="handleSaved"
    />
    <SimulateDrawer
      v-model:open="simulateOpen"
      :definition-id="definitionId"
      :document="mimicPreview.document"
    />
  </div>
</template>

<style scoped>
/*
 * 布局内容区（main）高度由内容撑开，页面 h-full 无法获得确定高度，
 * 会让设计器三栏一起被页面滚动。这里按固定头部 tabbar 高度锁定视口剩余高度，
 * 使左大纲 / 中画布 / 右属性面板各自在内部滚动。
 */
.workflow-design-page {
  height: calc(100vh - var(--vben-header-height, 0px));
  overflow: hidden;
}
</style>
