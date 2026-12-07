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
});

const title = ref(t('pages.system.aiKnowledge.addTitle'));
const embeddingOptions = ref<{ label: string; value: string }[]>([]);
const rerankOptions = ref<{ label: string; value: string }[]>([]);

const rules = computed(() => ({
  name: [
    { required: true, message: t('pages.system.aiKnowledge.nameRequired') },
    { max: 100, message: t('pages.system.aiKnowledge.nameMaxLength') },
  ],
  description: [
    { max: 500, message: t('pages.system.aiKnowledge.descriptionMaxLength') },
  ],
  embeddingModelKey: [
    {
      required: true,
      message: t('pages.system.aiKnowledge.selectModelRequired'),
    },
  ],
}));

/** 与后端 Domain/AiKnowledgeChunkSizing 的取值域保持一致，仅用于输入框即时约束 */
const CHUNK_TARGET_MIN = 100;
const CHUNK_TARGET_MAX = 8000;

/** 分块预设选项：清空表示沿用全局策略 */
const presetOptions = computed(() => [
  { value: 'paper', label: t('pages.system.aiKnowledge.presetPaper') },
  { value: 'laws', label: t('pages.system.aiKnowledge.presetLaws') },
  { value: 'table', label: t('pages.system.aiKnowledge.presetTable') },
  {
    value: 'presentation',
    label: t('pages.system.aiKnowledge.presetPresentation'),
  },
  { value: 'one', label: t('pages.system.aiKnowledge.presetOne') },
]);

/** 自动生成问题三态：null 表示沿用全局开关 */
const autoQuestionsOptions = computed(() => [
  {
    value: 'inherit',
    label: t('pages.system.aiKnowledge.autoQuestionsInherit'),
  },
  { value: 'on', label: t('pages.system.aiKnowledge.autoQuestionsOn') },
  { value: 'off', label: t('pages.system.aiKnowledge.autoQuestionsOff') },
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

watch(
  () => props.open,
  async (open) => {
    if (!open) {
      return;
    }
    const record = props.record;
    title.value = record
      ? t('pages.system.aiKnowledge.editTitle')
      : t('pages.system.aiKnowledge.addTitle');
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
        };
    loading.value = true;
    // 两个模型列表互不阻断：Embedding 失败仍可重试表单，重排失败只降级为「不启用」。
    const [embeddingResult, rerankResult] = await Promise.allSettled([
      aiKnowledgeEmbeddingModels(),
      aiKnowledgeRerankModels(),
    ]);
    if (embeddingResult.status === 'fulfilled') {
      modelOptions.value = embeddingResult.value;
      embeddingOptions.value = modelOptions.value.map((model) => ({
        value: model.modelKey,
        label: `${model.displayName}（${model.modelKey}）${model.enabled ? '' : ` · ${t('pages.system.aiKnowledge.modelDisabled')}`}${model.dimension ? ` · ${t('pages.system.aiKnowledge.dimension', { count: model.dimension })}` : ''}`,
      }));
    } else {
      const caught = embeddingResult.reason;
      message.error(
        caught instanceof Error
          ? caught.message
          : t('pages.system.aiKnowledge.modelLoadFailed'),
      );
    }
    if (rerankResult.status === 'fulfilled') {
      rerankOptions.value = rerankResult.value.map((model) => ({
        value: model.modelKey,
        label: `${model.displayName}（${model.modelKey}）${model.enabled ? '' : ` · ${t('pages.system.aiKnowledge.modelDisabled')}`}`,
      }));
    } else {
      // 选项拉取失败不阻断保存：下拉退化为仅可清空/手填，后端保存期仍会做存在性与类型校验。
      rerankOptions.value = [];
      const caught = rerankResult.reason;
      message.warning(
        caught instanceof Error
          ? caught.message
          : t('pages.system.aiKnowledge.rerankModelsLoadFailed'),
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
    };
    if (
      props.record &&
      props.record.embeddingModelKey !== payload.embeddingModelKey
    ) {
      const confirmed = await new Promise<boolean>((resolve) => {
        const docCount = props.record?.documentCount ?? 0;
        Modal.confirm({
          title: t('pages.system.aiKnowledge.changeModelTitle'),
          content: t('pages.system.aiKnowledge.changeModelContent', {
            count: docCount,
          }),
          okText: t('pages.system.aiKnowledge.confirmChange'),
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
        (props.record.autoQuestions ?? null) !== payload.autoQuestions;
      if (sizingChanged) {
        const confirmed = await new Promise<boolean>((resolve) => {
          const docCount = props.record?.documentCount ?? 0;
          Modal.confirm({
            title: t('pages.system.aiKnowledge.changeSizingTitle'),
            content: t('pages.system.aiKnowledge.changeSizingContent', {
              count: docCount,
            }),
            okText: t('pages.system.aiKnowledge.confirmModify'),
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
    message.success(t('pages.system.aiKnowledge.saveSuccess'));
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
        <FormItem :label="$t('pages.system.aiKnowledge.nameLabel')" name="name">
          <Input
            v-model:value="formData.name"
            :maxlength="100"
            allow-clear
            :placeholder="$t('pages.system.aiKnowledge.namePlaceholder')"
          />
        </FormItem>
        <FormItem
          :label="$t('pages.system.aiKnowledge.descriptionLabel')"
          name="description"
        >
          <TextArea
            v-model:value="formData.description"
            :maxlength="500"
            :rows="3"
            allow-clear
            :placeholder="$t('pages.system.aiKnowledge.descriptionPlaceholder')"
          />
        </FormItem>
        <FormItem
          :label="$t('pages.system.aiKnowledge.embeddingModel')"
          name="embeddingModelKey"
          :tooltip="$t('pages.system.aiKnowledge.embeddingExtra')"
        >
          <Select
            v-model:value="formData.embeddingModelKey"
            :options="embeddingOptions"
            :loading="loading"
            allow-clear
            :placeholder="$t('pages.system.aiKnowledge.selectModelPlaceholder')"
            show-search
            option-filter-prop="label"
          />
          <Empty
            v-if="!loading && embeddingOptions.length === 0"
            :description="false"
            class="py-2"
          >
            <span class="text-muted-foreground text-sm">
              {{ $t('pages.system.aiKnowledge.addModelHint') }}
            </span>
          </Empty>
        </FormItem>
        <FormItem
          :label="$t('pages.system.aiKnowledge.rerankFieldLabel')"
          name="rerankModelKey"
          :tooltip="$t('pages.system.aiKnowledge.rerankFieldExtra')"
        >
          <Select
            v-model:value="formData.rerankModelKey"
            :options="rerankOptions"
            :loading="loading"
            allow-clear
            :placeholder="$t('pages.system.aiKnowledge.rerankFieldPlaceholder')"
            show-search
            option-filter-prop="label"
          />
        </FormItem>
        <div class="text-muted-foreground mb-2 text-xs">
          {{ $t('pages.system.aiKnowledge.sizingHint') }}
        </div>
        <div class="grid grid-cols-2 gap-x-4">
          <FormItem
            :label="$t('pages.system.aiKnowledge.chunkTargetLabel')"
            name="chunkTargetChars"
            :tooltip="$t('pages.system.aiKnowledge.chunkTargetExtra')"
          >
            <FormInputNumber
              v-model:value="formData.chunkTargetChars"
              class="w-full"
              :max="CHUNK_TARGET_MAX"
              :min="CHUNK_TARGET_MIN"
              :step="50"
              :placeholder="$t('pages.system.aiKnowledge.useGlobalPlaceholder')"
            />
          </FormItem>
          <FormItem
            :label="$t('pages.system.aiKnowledge.chunkOverlapLabel')"
            name="chunkOverlapChars"
            :tooltip="$t('pages.system.aiKnowledge.chunkOverlapExtra')"
          >
            <FormInputNumber
              v-model:value="formData.chunkOverlapChars"
              class="w-full"
              :max="CHUNK_TARGET_MAX"
              :min="0"
              :step="10"
              :placeholder="$t('pages.system.aiKnowledge.useGlobalPlaceholder')"
            />
          </FormItem>
        </div>
        <div class="text-muted-foreground mb-2 text-xs">
          {{ $t('pages.system.aiKnowledge.autoQuestionsLabel') }}
        </div>
        <div class="grid grid-cols-2 gap-x-4">
          <FormItem
            :label="$t('pages.system.aiKnowledge.chunkingPresetLabel')"
            name="chunkingPreset"
          >
            <Select
              v-model:value="formData.chunkingPreset"
              :options="presetOptions"
              allow-clear
              :placeholder="
                $t('pages.system.aiKnowledge.chunkingPresetInherit')
              "
            />
          </FormItem>
          <FormItem
            :label="$t('pages.system.aiKnowledge.chunkOverlapPercentLabel')"
            name="chunkOverlapPercent"
            :tooltip="$t('pages.system.aiKnowledge.chunkOverlapPercentExtra')"
          >
            <FormInputNumber
              v-model:value="formData.chunkOverlapPercent"
              class="w-full"
              :max="50"
              :min="0"
              :step="5"
              :placeholder="$t('pages.system.aiKnowledge.useGlobalPlaceholder')"
            />
          </FormItem>
        </div>
        <FormItem
          :label="$t('pages.system.aiKnowledge.autoQuestionsLabel')"
          name="autoQuestions"
        >
          <Select
            v-model:value="autoQuestionsModel"
            :options="autoQuestionsOptions"
          />
        </FormItem>
        <FormItem
          :label="$t('pages.system.aiKnowledge.metadataSchemaLabel')"
          name="metadataSchemaJson"
          :tooltip="$t('pages.system.aiKnowledge.metadataSchemaExtra')"
        >
          <TextArea
            v-model:value="formData.metadataSchemaJson"
            :rows="3"
            allow-clear
            :placeholder="
              $t('pages.system.aiKnowledge.metadataSchemaPlaceholder')
            "
          />
        </FormItem>
      </Form>
    </Spin>
  </Modal>
</template>
