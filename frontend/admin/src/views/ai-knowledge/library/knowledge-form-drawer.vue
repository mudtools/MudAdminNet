<script setup lang="ts">
import type { AiKnowledge } from '@/api/ai/knowledge/model';
import type { ID } from '@/api/common';
import type { FormInstance } from 'antdv-next';

import { computed, useTemplateRef } from 'vue';

import { useVbenDrawer } from '@/components';
import { formLabelCol } from '@mud/foundation';
import { useMudI18n } from '@mud/ui/locales';
import { Collapse, CollapsePanel, Form } from 'antdv-next';

import KnowledgeBasicFields from './components/knowledge-basic-fields.vue';
import KnowledgeChunkingFields from './components/knowledge-chunking-fields.vue';
import KnowledgeRetrievalFields from './components/knowledge-retrieval-fields.vue';
import { useKnowledgeForm } from './knowledge-form/use-knowledge-form';

const emit = defineEmits<{ created: [id: ID]; reload: [] }>();

const { t } = useMudI18n();

/**
 * 标签列要容纳「Embedding 模型」这类中英混排 + 必填星号 + 问号图标，
 * 112px 会裁掉末字；与同类抽屉（132~140px）对齐并留出余量。
 */
const LABEL_COL = formLabelCol(148);

const formRef = useTemplateRef<FormInstance>('formRef');
const formBodyRef = useTemplateRef<HTMLElement>('formBodyRef');

const [BasicDrawer, drawerApi] = useVbenDrawer({
  // 16 个字段误触遮罩即丢失，代价过高：只允许显式关闭
  closeOnClickModal: false,
  onBeforeClose: () => form.beforeClose(),
  onConfirm: () => form.submit(),
  async onOpenChange(isOpen) {
    if (!isOpen) {
      return null;
    }
    const { record } = drawerApi.getData<{ record?: AiKnowledge | null }>();
    await form.open(record ?? null);
    return null;
  },
});

const form = useKnowledgeForm({
  clearValidate: () => formRef.value?.clearValidate?.(),
  closeDrawer: () => drawerApi.close(),
  getFormBody: () => formBodyRef.value,
  lockDrawer: (locked) => drawerApi.lock(locked),
  notifyCreated: (id) => emit('created', id),
  notifyReload: () => emit('reload'),
  validateForm: async () => await formRef.value?.validate(),
});

const {
  activeGroups,
  autoQuestionsModel,
  autoQuestionsOptions,
  claimFilterModel,
  claimFilterOptions,
  chunkingCustomized,
  chunkingTitle,
  currentRecord,
  embeddingHasOptions,
  embeddingLoaded,
  formData,
  handleEmbeddingError,
  handleEmbeddingLoaded,
  handleRerankError,
  handleVisionError,
  loading,
  ocrModeOptions,
  parentChildModel,
  parentChildOptions,
  presetOptions,
  rankFeatureModel,
  restoreChunking,
  restoreRetrieval,
  retrievalCustomized,
  retrievalTitle,
  rules,
  vectorOnlyModel,
  vectorOnlyOptions,
} = form;

const title = computed(() =>
  currentRecord.value
    ? t('pages.ai.knowledge.editTitle')
    : t('pages.ai.knowledge.addTitle'),
);
</script>

<template>
  <BasicDrawer :title="title" :size="720">
    <Form ref="formRef" :label-col="LABEL_COL" :model="formData" :rules="rules">
      <div ref="formBodyRef" class="knowledge-form-body">
        <KnowledgeBasicFields
          v-model:name="formData.name"
          v-model:description="formData.description"
          v-model:embedding-model-key="formData.embeddingModelKey"
          v-model:rerank-model-key="formData.rerankModelKey"
          v-model:visual-model-key="formData.visualModelKey"
          v-model:default-ocr-mode="formData.defaultOcrMode"
          :loading="loading"
          :embedding-loaded="embeddingLoaded"
          :embedding-has-options="embeddingHasOptions"
          :ocr-mode-options="ocrModeOptions"
          @embedding-error="handleEmbeddingError"
          @embedding-loaded="handleEmbeddingLoaded"
          @rerank-error="handleRerankError"
          @vision-error="handleVisionError"
        />

        <Collapse v-model:active-key="activeGroups" ghost size="small">
          <CollapsePanel key="chunking" :header="chunkingTitle" force-render>
            <KnowledgeChunkingFields
              v-model:chunk-target-chars="formData.chunkTargetChars"
              v-model:chunk-overlap-chars="formData.chunkOverlapChars"
              v-model:chunking-preset="formData.chunkingPreset"
              v-model:chunk-overlap-percent="formData.chunkOverlapPercent"
              v-model:auto-questions="autoQuestionsModel"
              v-model:parent-child="parentChildModel"
              v-model:metadata-schema-json="formData.metadataSchemaJson"
              :customized="chunkingCustomized"
              :preset-options="presetOptions"
              :auto-questions-options="autoQuestionsOptions"
              :parent-child-options="parentChildOptions"
              @restore="restoreChunking"
            />
          </CollapsePanel>

          <CollapsePanel key="retrieval" :header="retrievalTitle" force-render>
            <KnowledgeRetrievalFields
              v-model:vector-similarity-weight="formData.vectorSimilarityWeight"
              v-model:vector-only="vectorOnlyModel"
              v-model:rank-feature-enabled="rankFeatureModel"
              v-model:claim-filter-enabled="claimFilterModel"
              :claim-filter-options="claimFilterOptions"
              :customized="retrievalCustomized"
              :vector-only-options="vectorOnlyOptions"
              @restore="restoreRetrieval"
            />
          </CollapsePanel>
        </Collapse>
      </div>
    </Form>
  </BasicDrawer>
</template>

<style scoped>
/*
 * antd 的标签列默认 nowrap + overflow:hidden，中英文长标签会被裁掉半个字。
 * 固定列宽下允许换行：宁可占两行，也不丢字。
 */
.knowledge-form-body :deep(.ant-form-item .ant-form-item-label) {
  white-space: normal;
}

.knowledge-form-body :deep(.ant-form-item .ant-form-item-label > label) {
  align-items: center;
  height: auto;
  min-height: 32px;
  line-height: 1.45;
}
</style>
