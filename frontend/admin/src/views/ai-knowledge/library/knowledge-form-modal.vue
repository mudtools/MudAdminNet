<script setup lang="ts">
import type {
  AiKnowledge,
  AiKnowledgeEmbeddingModelOption,
  AiKnowledgePayload,
  AiKnowledgeUpdatePayload,
} from '@/api/ai/knowledge/model';

import { computed, ref, watch } from 'vue';

import {
  aiKnowledgeAdd,
  aiKnowledgeEmbeddingModels,
  aiKnowledgeRerankModels,
  aiKnowledgeUpdate,
  aiKnowledgeVisionModels,
} from '@/api/ai/knowledge';
import { FormInputNumber } from '@/components/global/form';
import { formLabelCol } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import {
  Empty,
  Form,
  FormItem,
  Input,
  message,
  Modal,
  Select,
  Spin,
  Switch,
  TextArea,
} from 'antdv-next';

const props = defineProps<{
  open: boolean;
  record?: AiKnowledge | null;
}>();
const emit = defineEmits<{
  reload: [];
  'update:open': [value: boolean];
}>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

/** 标签列略宽于全局 100px，给提示图标留位置，避免「Embedding 模型」等长标签被挤压 */
const MODAL_LABEL_COL = formLabelCol(132);

const loading = ref(false);
const saving = ref(false);
const modelOptions = ref<AiKnowledgeEmbeddingModelOption[]>([]);
const formRef = ref();
const formData = ref<AiKnowledgePayload>({
  name: '',
  description: null,
  embeddingModelKey: '',
  rerankModelKey: null,
  chunkTargetChars: null,
  chunkOverlapChars: null,
  metadataSchemaJson: null,
  chunkingPreset: null,
  chunkOverlapPercent: null,
  autoQuestions: null,
  parentChild: null,
  vectorSimilarityWeight: null,
  vectorOnly: null,
  rankFeatureEnabled: false,
  defaultOcrMode: null,
  visualModelKey: null,
});

const title = ref(t('pages.ai.knowledge.addTitle'));
const embeddingOptions = ref<{ label: string; value: string }[]>([]);
const rerankOptions = ref<{ label: string; value: string }[]>([]);
const visionOptions = ref<{ label: string; value: string }[]>([]);

const rules = computed(() => ({
  name: [
    { required: true, message: t('pages.ai.knowledge.nameRequired') },
    { max: 100, message: t('pages.ai.knowledge.nameMaxLength') },
  ],
  description: [
    { max: 500, message: t('pages.ai.knowledge.descriptionMaxLength') },
  ],
  embeddingModelKey: [
    {
      required: true,
      message: t('pages.ai.knowledge.selectModelRequired'),
    },
  ],
}));

/** 与后端 Domain/AiKnowledgeChunkSizing 的取值域保持一致，仅用于输入框即时约束 */
const CHUNK_TARGET_MIN = 100;
const CHUNK_TARGET_MAX = 8000;

/** 分块预设选项：清空表示沿用全局策略 */
const presetOptions = computed(() => [
  { value: 'paper', label: t('pages.ai.knowledge.presetPaper') },
  { value: 'laws', label: t('pages.ai.knowledge.presetLaws') },
  { value: 'table', label: t('pages.ai.knowledge.presetTable') },
  {
    value: 'presentation',
    label: t('pages.ai.knowledge.presetPresentation'),
  },
  { value: 'one', label: t('pages.ai.knowledge.presetOne') },
  { value: 'qa', label: t('pages.ai.knowledge.presetQa') },
]);

/** 自动生成问题三态：null 表示沿用全局开关 */
const autoQuestionsOptions = computed(() => [
  {
    value: 'inherit',
    label: t('pages.ai.knowledge.autoQuestionsInherit'),
  },
  { value: 'on', label: t('pages.ai.knowledge.autoQuestionsOn') },
  { value: 'off', label: t('pages.ai.knowledge.autoQuestionsOff') },
]);
const autoQuestionsModel = computed({
  get: () => {
    const value = formData.value.autoQuestions;
    if (value === null || value === undefined) {
      return 'inherit';
    }
    return value ? 'on' : 'off';
  },
  set: (value: string) => {
    formData.value.autoQuestions = value === 'inherit' ? null : value === 'on';
  },
});

/** 父子分块三态：null 表示沿用全局配置 */
const parentChildOptions = computed(() => [
  {
    value: 'inherit',
    label: t('pages.ai.knowledge.parentChildInherit'),
  },
  { value: 'on', label: t('pages.ai.knowledge.parentChildOn') },
  { value: 'off', label: t('pages.ai.knowledge.parentChildOff') },
]);
const parentChildModel = computed({
  get: () => {
    const value = formData.value.parentChild;
    if (value === null || value === undefined) {
      return 'inherit';
    }
    return value ? 'on' : 'off';
  },
  set: (value: string) => {
    formData.value.parentChild = value === 'inherit' ? null : value === 'on';
  },
});

/** 纯向量三态：null 表示沿用全局混合检索开关 */
const vectorOnlyOptions = computed(() => [
  {
    value: 'inherit',
    label: t('pages.ai.knowledge.vectorOnlyInherit'),
  },
  { value: 'on', label: t('pages.ai.knowledge.vectorOnlyOn') },
  { value: 'off', label: t('pages.ai.knowledge.vectorOnlyOff') },
]);
const vectorOnlyModel = computed({
  get: () => {
    const value = formData.value.vectorOnly;
    if (value === null || value === undefined) {
      return 'inherit';
    }
    return value ? 'on' : 'off';
  },
  set: (value: string) => {
    formData.value.vectorOnly = value === 'inherit' ? null : value === 'on';
  },
});

/** rank feature 开关是纯布尔语义（无「沿用」档），表单内归一化为 boolean */
const rankFeatureModel = computed({
  get: () => formData.value.rankFeatureEnabled ?? false,
  set: (value: boolean) => {
    formData.value.rankFeatureEnabled = value;
  },
});

/** 默认解析档位：留空沿用系统默认（Enhanced） */
const ocrModeOptions = computed(() => [
  { value: 'Basic', label: t('pages.ai.knowledge.ocrModeBasic') },
  { value: 'Enhanced', label: t('pages.ai.knowledge.ocrModeEnhanced') },
  { value: 'Vision', label: t('pages.ai.knowledge.ocrModeVision') },
]);

watch(
  () => props.open,
  async (open) => {
    if (!open) {
      return;
    }
    const record = props.record;
    title.value = record
      ? t('pages.ai.knowledge.editTitle')
      : t('pages.ai.knowledge.addTitle');
    formData.value = record
      ? {
          name: record.name,
          description: record.description ?? null,
          embeddingModelKey: record.embeddingModelKey,
          rerankModelKey: record.rerankModelKey ?? null,
          chunkTargetChars: record.chunkTargetChars ?? null,
          chunkOverlapChars: record.chunkOverlapChars ?? null,
          metadataSchemaJson: record.metadataSchemaJson ?? null,
          chunkingPreset: record.chunkingPreset ?? null,
          chunkOverlapPercent: record.chunkOverlapPercent ?? null,
          autoQuestions: record.autoQuestions ?? null,
          parentChild: record.parentChild ?? null,
          vectorSimilarityWeight: record.vectorSimilarityWeight ?? null,
          vectorOnly: record.vectorOnly ?? null,
          rankFeatureEnabled: record.rankFeatureEnabled ?? false,
          defaultOcrMode: record.defaultOcrMode ?? null,
          visualModelKey: record.visualModelKey ?? null,
        }
      : {
          name: '',
          description: null,
          embeddingModelKey: '',
          rerankModelKey: null,
          chunkTargetChars: null,
          chunkOverlapChars: null,
          metadataSchemaJson: null,
          chunkingPreset: null,
          chunkOverlapPercent: null,
          autoQuestions: null,
          parentChild: null,
          vectorSimilarityWeight: null,
          vectorOnly: null,
          rankFeatureEnabled: false,
          defaultOcrMode: null,
          visualModelKey: null,
        };
    loading.value = true;
    // 三个模型列表互不阻断：Embedding 失败仍可重试表单，重排/视觉失败只降级为空选项。
    const [embeddingResult, rerankResult, visionResult] =
      await Promise.allSettled([
        aiKnowledgeEmbeddingModels(),
        aiKnowledgeRerankModels(),
        aiKnowledgeVisionModels(),
      ]);
    if (embeddingResult.status === 'fulfilled') {
      modelOptions.value = embeddingResult.value;
      embeddingOptions.value = modelOptions.value.map((model) => ({
        value: model.modelKey,
        label: `${model.displayName}（${model.modelKey}）${model.enabled ? '' : ` · ${t('pages.ai.knowledge.modelDisabled')}`}${model.dimension ? ` · ${t('pages.ai.knowledge.dimension', { count: model.dimension })}` : ''}`,
      }));
    } else {
      const caught = embeddingResult.reason;
      message.error(
        caught instanceof Error
          ? caught.message
          : t('pages.ai.knowledge.modelLoadFailed'),
      );
    }
    if (rerankResult.status === 'fulfilled') {
      rerankOptions.value = rerankResult.value.map((model) => ({
        value: model.modelKey,
        label: `${model.displayName}（${model.modelKey}）${model.enabled ? '' : ` · ${t('pages.ai.knowledge.modelDisabled')}`}`,
      }));
    } else {
      // 选项拉取失败不阻断保存：下拉退化为仅可清空/手填，后端保存期仍会做存在性与类型校验。
      rerankOptions.value = [];
      const caught = rerankResult.reason;
      message.warning(
        caught instanceof Error
          ? caught.message
          : t('pages.ai.knowledge.rerankModelsLoadFailed'),
      );
    }
    if (visionResult.status === 'fulfilled') {
      visionOptions.value = visionResult.value.map((model) => ({
        value: model.modelKey,
        label: `${model.displayName}（${model.modelKey}）${model.enabled ? '' : ` · ${t('pages.ai.knowledge.modelDisabled')}`}`,
      }));
    } else {
      visionOptions.value = [];
      const caught = visionResult.reason;
      message.warning(
        caught instanceof Error
          ? caught.message
          : t('pages.ai.knowledge.visionModelsLoadFailed'),
      );
    }
    loading.value = false;
  },
);

async function handleSubmit() {
  try {
    await formRef.value?.validate();
    saving.value = true;
    const payload = {
      name: formData.value.name.trim(),
      description: formData.value.description?.trim() || null,
      embeddingModelKey: formData.value.embeddingModelKey,
      // 重排是查询期策略：清空即关闭，不触发重建索引确认。
      rerankModelKey: formData.value.rerankModelKey || null,
      chunkTargetChars: formData.value.chunkTargetChars ?? null,
      chunkOverlapChars: formData.value.chunkOverlapChars ?? null,
      metadataSchemaJson: formData.value.metadataSchemaJson?.trim() || null,
      chunkingPreset: formData.value.chunkingPreset || null,
      chunkOverlapPercent: formData.value.chunkOverlapPercent ?? null,
      autoQuestions: formData.value.autoQuestions ?? null,
      parentChild: formData.value.parentChild ?? null,
      // 融合口径只影响查询期排序，变更不触发重建索引确认。
      vectorSimilarityWeight: formData.value.vectorSimilarityWeight ?? null,
      vectorOnly: formData.value.vectorOnly ?? null,
      rankFeatureEnabled: formData.value.rankFeatureEnabled ?? false,
      defaultOcrMode: formData.value.defaultOcrMode ?? null,
      // 视觉模型只影响 Vision 档的后续重跑，清空即回落到全局默认视觉模型。
      visualModelKey: formData.value.visualModelKey || null,
    };
    if (
      props.record &&
      props.record.embeddingModelKey !== payload.embeddingModelKey
    ) {
      const confirmed = await new Promise<boolean>((resolve) => {
        const docCount = props.record?.documentCount ?? 0;
        Modal.confirm({
          title: t('pages.ai.knowledge.changeModelTitle'),
          content: t('pages.ai.knowledge.changeModelContent', {
            count: docCount,
          }),
          okText: t('pages.ai.knowledge.confirmChange'),
          cancelText: t('pages.common.cancel'),
          onCancel: () => resolve(false),
          onOk: () => resolve(true),
        });
      });
      if (!confirmed) {
        return;
      }
    }
    if (props.record) {
      const sizingChanged =
        (props.record.chunkTargetChars ?? null) !== payload.chunkTargetChars ||
        (props.record.chunkOverlapChars ?? null) !==
          payload.chunkOverlapChars ||
        (props.record.chunkingPreset ?? null) !== payload.chunkingPreset ||
        (props.record.chunkOverlapPercent ?? null) !==
          payload.chunkOverlapPercent ||
        (props.record.metadataSchemaJson ?? null) !==
          payload.metadataSchemaJson ||
        (props.record.autoQuestions ?? null) !== payload.autoQuestions ||
        (props.record.parentChild ?? null) !== payload.parentChild;
      if (sizingChanged) {
        const confirmed = await new Promise<boolean>((resolve) => {
          const docCount = props.record?.documentCount ?? 0;
          Modal.confirm({
            title: t('pages.ai.knowledge.changeSizingTitle'),
            content: t('pages.ai.knowledge.changeSizingContent', {
              count: docCount,
            }),
            okText: t('pages.ai.knowledge.confirmModify'),
            cancelText: t('pages.common.cancel'),
            onCancel: () => resolve(false),
            onOk: () => resolve(true),
          });
        });
        if (!confirmed) {
          return;
        }
      }
    }
    if (props.record) {
      const update: AiKnowledgeUpdatePayload = {
        ...payload,
        id: props.record.id,
        version: props.record.version ?? 1,
      };
      await aiKnowledgeUpdate(update);
    } else {
      await aiKnowledgeAdd(payload);
    }
    message.success(t('pages.ai.knowledge.saveSuccess'));
    emit('reload');
    emit('update:open', false);
  } catch (caught) {
    if (caught instanceof Error) {
      message.error(caught.message);
    }
  } finally {
    saving.value = false;
  }
}
</script>

<template>
  <Modal
    :confirm-loading="saving"
    :open="open"
    :title="title"
    width="640px"
    @cancel="emit('update:open', false)"
    @ok="handleSubmit"
  >
    <Spin :spinning="loading">
      <Form
        ref="formRef"
        :label-col="MODAL_LABEL_COL"
        :model="formData"
        :rules="rules"
      >
        <FormItem :label="$t('pages.ai.knowledge.nameLabel')" name="name">
          <Input
            v-model:value="formData.name"
            :maxlength="100"
            allow-clear
            :placeholder="$t('pages.ai.knowledge.namePlaceholder')"
          />
        </FormItem>
        <FormItem
          :label="$t('pages.ai.knowledge.descriptionLabel')"
          name="description"
        >
          <TextArea
            v-model:value="formData.description"
            :maxlength="500"
            :rows="3"
            allow-clear
            :placeholder="$t('pages.ai.knowledge.descriptionPlaceholder')"
          />
        </FormItem>
        <FormItem
          :label="$t('pages.ai.knowledge.embeddingModel')"
          name="embeddingModelKey"
          :tooltip="$t('pages.ai.knowledge.embeddingExtra')"
        >
          <Select
            v-model:value="formData.embeddingModelKey"
            :options="embeddingOptions"
            :loading="loading"
            allow-clear
            :placeholder="$t('pages.ai.knowledge.selectModelPlaceholder')"
            show-search
            option-filter-prop="label"
          />
          <Empty
            v-if="!loading && embeddingOptions.length === 0"
            :description="false"
            class="py-2"
          >
            <span class="text-muted-foreground text-sm">
              {{ $t('pages.ai.knowledge.addModelHint') }}
            </span>
          </Empty>
        </FormItem>
        <FormItem
          :label="$t('pages.ai.knowledge.rerankFieldLabel')"
          name="rerankModelKey"
          :tooltip="$t('pages.ai.knowledge.rerankFieldExtra')"
        >
          <Select
            v-model:value="formData.rerankModelKey"
            :options="rerankOptions"
            :loading="loading"
            allow-clear
            :placeholder="$t('pages.ai.knowledge.rerankFieldPlaceholder')"
            show-search
            option-filter-prop="label"
          />
        </FormItem>
        <div class="text-muted-foreground mb-2 text-xs">
          {{ $t('pages.ai.knowledge.sizingHint') }}
        </div>
        <div class="grid grid-cols-2 gap-x-4">
          <FormItem
            :label="$t('pages.ai.knowledge.chunkTargetLabel')"
            name="chunkTargetChars"
            :tooltip="$t('pages.ai.knowledge.chunkTargetExtra')"
          >
            <FormInputNumber
              v-model:value="formData.chunkTargetChars"
              class="w-full"
              :max="CHUNK_TARGET_MAX"
              :min="CHUNK_TARGET_MIN"
              :step="50"
              :placeholder="$t('pages.ai.knowledge.useGlobalPlaceholder')"
            />
          </FormItem>
          <FormItem
            :label="$t('pages.ai.knowledge.chunkOverlapLabel')"
            name="chunkOverlapChars"
            :tooltip="$t('pages.ai.knowledge.chunkOverlapExtra')"
          >
            <FormInputNumber
              v-model:value="formData.chunkOverlapChars"
              class="w-full"
              :max="CHUNK_TARGET_MAX"
              :min="0"
              :step="10"
              :placeholder="$t('pages.ai.knowledge.useGlobalPlaceholder')"
            />
          </FormItem>
        </div>
        <div class="text-muted-foreground mb-2 text-xs">
          {{ $t('pages.ai.knowledge.autoQuestionsLabel') }}
        </div>
        <div class="grid grid-cols-2 gap-x-4">
          <FormItem
            :label="$t('pages.ai.knowledge.chunkingPresetLabel')"
            name="chunkingPreset"
          >
            <Select
              v-model:value="formData.chunkingPreset"
              :options="presetOptions"
              allow-clear
              :placeholder="$t('pages.ai.knowledge.chunkingPresetInherit')"
            />
          </FormItem>
          <FormItem
            :label="$t('pages.ai.knowledge.chunkOverlapPercentLabel')"
            name="chunkOverlapPercent"
            :tooltip="$t('pages.ai.knowledge.chunkOverlapPercentExtra')"
          >
            <FormInputNumber
              v-model:value="formData.chunkOverlapPercent"
              class="w-full"
              :max="50"
              :min="0"
              :step="5"
              :placeholder="$t('pages.ai.knowledge.useGlobalPlaceholder')"
            />
          </FormItem>
        </div>
        <FormItem
          :label="$t('pages.ai.knowledge.autoQuestionsLabel')"
          name="autoQuestions"
        >
          <Select
            v-model:value="autoQuestionsModel"
            :options="autoQuestionsOptions"
          />
        </FormItem>
        <FormItem
          :label="$t('pages.ai.knowledge.parentChildLabel')"
          name="parentChild"
          :tooltip="$t('pages.ai.knowledge.parentChildExtra')"
        >
          <Select
            v-model:value="parentChildModel"
            :options="parentChildOptions"
          />
        </FormItem>
        <div class="grid grid-cols-2 gap-x-4">
          <FormItem
            :label="$t('pages.ai.knowledge.vectorWeightLabel')"
            name="vectorSimilarityWeight"
            :tooltip="$t('pages.ai.knowledge.vectorWeightExtra')"
          >
            <FormInputNumber
              v-model:value="formData.vectorSimilarityWeight"
              class="w-full"
              :max="1"
              :min="0"
              :step="0.05"
              :placeholder="$t('pages.ai.knowledge.useGlobalPlaceholder')"
            />
          </FormItem>
          <FormItem
            :label="$t('pages.ai.knowledge.vectorOnlyLabel')"
            name="vectorOnly"
            :tooltip="$t('pages.ai.knowledge.vectorOnlyExtra')"
          >
            <Select
              v-model:value="vectorOnlyModel"
              :options="vectorOnlyOptions"
            />
          </FormItem>
        </div>
        <FormItem
          :label="$t('pages.ai.knowledge.rankFeatureLabel')"
          name="rankFeatureEnabled"
          :tooltip="$t('pages.ai.knowledge.rankFeatureExtra')"
        >
          <Switch v-model:checked="rankFeatureModel" />
        </FormItem>
        <FormItem
          :label="$t('pages.ai.knowledge.defaultOcrModeLabel')"
          name="defaultOcrMode"
          :tooltip="$t('pages.ai.knowledge.defaultOcrModeExtra')"
        >
          <Select
            v-model:value="formData.defaultOcrMode"
            :options="ocrModeOptions"
            allow-clear
            :placeholder="$t('pages.ai.knowledge.defaultOcrModeInherit')"
          />
        </FormItem>
        <FormItem
          :label="$t('pages.ai.knowledge.visualModelLabel')"
          name="visualModelKey"
          :tooltip="$t('pages.ai.knowledge.visualModelExtra')"
        >
          <Select
            v-model:value="formData.visualModelKey"
            :options="visionOptions"
            :loading="loading"
            allow-clear
            :placeholder="$t('pages.ai.knowledge.visualModelPlaceholder')"
            show-search
            option-filter-prop="label"
          />
        </FormItem>
        <FormItem
          :label="$t('pages.ai.knowledge.metadataSchemaLabel')"
          name="metadataSchemaJson"
          :tooltip="$t('pages.ai.knowledge.metadataSchemaExtra')"
        >
          <TextArea
            v-model:value="formData.metadataSchemaJson"
            :rows="3"
            allow-clear
            :placeholder="$t('pages.ai.knowledge.metadataSchemaPlaceholder')"
          />
        </FormItem>
      </Form>
    </Spin>
  </Modal>
</template>
