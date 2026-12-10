<script setup lang="ts">
import type {
  AiKnowledge,
  AiKnowledgeEmbeddingModelOption,
  AiKnowledgePayload,
  AiKnowledgeUpdatePayload,
} from '@/api/ai/knowledge/model';
import type { ID } from '@/api/common';
import type { AntdFormRules } from '@/types/form';

import { computed, h, nextTick, ref } from 'vue';

import {
  aiKnowledgeAdd,
  aiKnowledgeEmbeddingModels,
  aiKnowledgeRerankModels,
  aiKnowledgeUpdate,
  aiKnowledgeVisionModels,
} from '@/api/ai/knowledge';
import { useVbenDrawer } from '@/components';
import { FormInputNumber } from '@/components/global/form';
import { formLabelCol } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import {
  Button,
  Collapse,
  CollapsePanel,
  Divider,
  Empty,
  Form,
  FormItem,
  Input,
  message,
  Modal,
  Select,
  Switch,
  TextArea,
} from 'antdv-next';

const emit = defineEmits<{ created: [id: ID]; reload: [] }>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

/**
 * 抽屉内标签列比全局 100px 略宽，容纳「Embedding 模型」等长标签；
 * 抽屉宽 720px 后无需再撑到 132px，给输入区留出可读宽度。
 */
const LABEL_COL = formLabelCol(112);

/** 与后端 Domain/AiKnowledgeChunkSizing 的取值域保持一致，仅用于输入框即时约束 */
const CHUNK_TARGET_MIN = 100;
const CHUNK_TARGET_MAX = 8000;

/** 折叠分组：默认收起，首屏只保留「建库必须」的 6 个字段 */
type GroupKey = 'chunking' | 'retrieval';

const loading = ref(false);
const currentRecord = ref<AiKnowledge | null>(null);
const embeddingOptions = ref<{ label: string; value: string }[]>([]);
const rerankOptions = ref<{ label: string; value: string }[]>([]);
const visionOptions = ref<{ label: string; value: string }[]>([]);
const modelOptions = ref<AiKnowledgeEmbeddingModelOption[]>([]);
const activeGroups = ref<GroupKey[]>([]);
const formRef = ref();
const formBodyRef = ref<HTMLElement>();
/** 打开面板与保存成功时的表单快照，用于关闭前判断是否有未保存修改 */
const initialSnapshot = ref('');

function getDefaultValues(): AiKnowledgePayload {
  return {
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
}

/** 编辑态回填：资产字段原样带出，未配置的高级项保持 null（=沿用全局） */
function fromRecord(record: AiKnowledge): AiKnowledgePayload {
  return {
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
  };
}

const formData = ref<AiKnowledgePayload>(getDefaultValues());

const title = computed(() =>
  currentRecord.value
    ? t('pages.ai.knowledge.editTitle')
    : t('pages.ai.knowledge.addTitle'),
);

/** 分块预设选项：清空表示沿用全局策略 */
const presetOptions = computed(() => [
  { value: 'paper', label: t('pages.ai.knowledge.presetPaper') },
  { value: 'laws', label: t('pages.ai.knowledge.presetLaws') },
  { value: 'table', label: t('pages.ai.knowledge.presetTable') },
  { value: 'presentation', label: t('pages.ai.knowledge.presetPresentation') },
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

const rules = computed<AntdFormRules<AiKnowledgePayload>>(() => ({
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
  // 折叠分组里的字段默认也参与校验（force-render），错误要能立刻指出问题
  metadataSchemaJson: [
    {
      validator: async (_rule: unknown, value: null | string) => {
        const text = (value ?? '').trim();
        if (!text) {
          return;
        }
        let parsed: unknown;
        try {
          parsed = JSON.parse(text);
        } catch {
          throw new Error(t('pages.ai.knowledge.metadataSchemaInvalid'));
        }
        if (!Array.isArray(parsed)) {
          throw new Error(t('pages.ai.knowledge.metadataSchemaInvalid'));
        }
      },
      trigger: 'blur',
    },
  ],
}));

/** 分组内「已自定义」数量：null/空串视为沿用全局，显式 false/0 也算自定义 */
function countCustomized(values: unknown[]): number {
  return values.filter(
    (value) => value !== null && value !== undefined && value !== '',
  ).length;
}

const chunkingCustomized = computed(() =>
  countCustomized([
    formData.value.chunkTargetChars,
    formData.value.chunkOverlapChars,
    formData.value.chunkingPreset,
    formData.value.chunkOverlapPercent,
    formData.value.autoQuestions,
    formData.value.parentChild,
    formData.value.metadataSchemaJson?.trim(),
  ]),
);

const retrievalCustomized = computed(() =>
  countCustomized([
    formData.value.vectorSimilarityWeight,
    formData.value.vectorOnly,
    formData.value.rankFeatureEnabled ? 'on' : null,
  ]),
);

/** 折叠标题带上自定义条数，收起时也能看出「这里被改过」 */
function sectionTitle(base: string, count: number): string {
  return count > 0
    ? `${base} · ${t('pages.ai.knowledge.sectionCustomized', { count })}`
    : base;
}

const chunkingTitle = computed(() =>
  sectionTitle(
    t('pages.ai.knowledge.sectionChunking'),
    chunkingCustomized.value,
  ),
);
const retrievalTitle = computed(() =>
  sectionTitle(
    t('pages.ai.knowledge.sectionRetrieval'),
    retrievalCustomized.value,
  ),
);

/** 一键恢复：把整组高级项退回「沿用全局」，避免逐个清空 */
function restoreChunking() {
  formData.value.chunkTargetChars = null;
  formData.value.chunkOverlapChars = null;
  formData.value.chunkingPreset = null;
  formData.value.chunkOverlapPercent = null;
  formData.value.autoQuestions = null;
  formData.value.parentChild = null;
  formData.value.metadataSchemaJson = null;
  message.success(t('pages.ai.knowledge.restoredToGlobal'));
}

function restoreRetrieval() {
  formData.value.vectorSimilarityWeight = null;
  formData.value.vectorOnly = null;
  formData.value.rankFeatureEnabled = false;
  message.success(t('pages.ai.knowledge.restoredToGlobal'));
}

function markPristine() {
  initialSnapshot.value = JSON.stringify(formData.value);
}

/** 有未保存修改时关闭需二次确认，避免误丢整组配置 */
const dirty = computed(
  () => JSON.stringify(formData.value) !== initialSnapshot.value,
);

/** 校验失败：展开错误所在分组、滚动并聚焦，避免「点了保存但看不见哪里错了」 */
const FIELD_GROUP: Record<string, GroupKey> = {
  chunkTargetChars: 'chunking',
  chunkOverlapChars: 'chunking',
  chunkingPreset: 'chunking',
  chunkOverlapPercent: 'chunking',
  autoQuestions: 'chunking',
  parentChild: 'chunking',
  metadataSchemaJson: 'chunking',
  vectorSimilarityWeight: 'retrieval',
  vectorOnly: 'retrieval',
  rankFeatureEnabled: 'retrieval',
};

function focusFirstError(error: unknown) {
  const fields =
    (error as { errorFields?: { name?: (number | string)[] }[] })
      ?.errorFields ?? [];
  const field = fields[0]?.name?.[0];
  const group = typeof field === 'string' ? FIELD_GROUP[field] : undefined;
  if (group && !activeGroups.value.includes(group)) {
    activeGroups.value = [...activeGroups.value, group];
  }
  void nextTick(() => {
    const item = formBodyRef.value?.querySelector('.ant-form-item-has-error');
    item?.scrollIntoView({ behavior: 'smooth', block: 'center' });
    item?.querySelector<HTMLElement>('input, textarea')?.focus();
  });
}

async function loadModels() {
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
}

function buildPayload(): AiKnowledgePayload {
  const data = formData.value;
  return {
    name: data.name.trim(),
    description: data.description?.trim() || null,
    embeddingModelKey: data.embeddingModelKey,
    // 重排是查询期策略：清空即关闭，不触发重建索引确认。
    rerankModelKey: data.rerankModelKey || null,
    chunkTargetChars: data.chunkTargetChars ?? null,
    chunkOverlapChars: data.chunkOverlapChars ?? null,
    metadataSchemaJson: data.metadataSchemaJson?.trim() || null,
    chunkingPreset: data.chunkingPreset || null,
    chunkOverlapPercent: data.chunkOverlapPercent ?? null,
    autoQuestions: data.autoQuestions ?? null,
    parentChild: data.parentChild ?? null,
    // 融合口径只影响查询期排序，变更不触发重建索引确认。
    vectorSimilarityWeight: data.vectorSimilarityWeight ?? null,
    vectorOnly: data.vectorOnly ?? null,
    rankFeatureEnabled: data.rankFeatureEnabled ?? false,
    defaultOcrMode: data.defaultOcrMode ?? null,
    // 视觉模型只影响 Vision 档的后续重跑，清空即回落到全局默认视觉模型。
    visualModelKey: data.visualModelKey || null,
  };
}

interface ChangeSummary {
  immediate: string[];
  rebuild: string[];
}

/** 空值/布尔归一化后比较，避免 null 与 undefined、「」「 」被误判成改动 */
function sameValue(left: unknown, right: unknown): boolean {
  // 布尔字段（如排序特征）缺失与 false 等价，否则老数据会凭空多出一条「已改动」
  if (typeof left === 'boolean' || typeof right === 'boolean') {
    return Boolean(left) === Boolean(right);
  }
  const normalize = (value: unknown) => {
    if (value === null || value === undefined) {
      return '';
    }
    return typeof value === 'string' ? value.trim() : String(value);
  };
  return normalize(left) === normalize(right);
}

/** 编辑态的变更清单：重建索引类与即时生效类分开，供一次确认里说明影响 */
function collectChanges(payload: AiKnowledgePayload): ChangeSummary {
  const summary: ChangeSummary = { immediate: [], rebuild: [] };
  const record = currentRecord.value;
  if (!record) {
    return summary;
  }
  const comparisons = [
    {
      label: t('pages.ai.knowledge.embeddingModel'),
      next: payload.embeddingModelKey,
      previous: record.embeddingModelKey,
      rebuild: true,
    },
    {
      label: t('pages.ai.knowledge.chunkTargetLabel'),
      next: payload.chunkTargetChars,
      previous: record.chunkTargetChars,
      rebuild: true,
    },
    {
      label: t('pages.ai.knowledge.chunkOverlapLabel'),
      next: payload.chunkOverlapChars,
      previous: record.chunkOverlapChars,
      rebuild: true,
    },
    {
      label: t('pages.ai.knowledge.chunkingPresetLabel'),
      next: payload.chunkingPreset,
      previous: record.chunkingPreset,
      rebuild: true,
    },
    {
      label: t('pages.ai.knowledge.chunkOverlapPercentLabel'),
      next: payload.chunkOverlapPercent,
      previous: record.chunkOverlapPercent,
      rebuild: true,
    },
    {
      label: t('pages.ai.knowledge.metadataSchemaLabel'),
      next: payload.metadataSchemaJson,
      previous: record.metadataSchemaJson,
      rebuild: true,
    },
    {
      label: t('pages.ai.knowledge.autoQuestionsLabel'),
      next: payload.autoQuestions,
      previous: record.autoQuestions,
      rebuild: true,
    },
    {
      label: t('pages.ai.knowledge.parentChildLabel'),
      next: payload.parentChild,
      previous: record.parentChild,
      rebuild: true,
    },
    {
      label: t('pages.ai.knowledge.rerankFieldLabel'),
      next: payload.rerankModelKey,
      previous: record.rerankModelKey,
      rebuild: false,
    },
    {
      label: t('pages.ai.knowledge.vectorWeightLabel'),
      next: payload.vectorSimilarityWeight,
      previous: record.vectorSimilarityWeight,
      rebuild: false,
    },
    {
      label: t('pages.ai.knowledge.vectorOnlyLabel'),
      next: payload.vectorOnly,
      previous: record.vectorOnly,
      rebuild: false,
    },
    {
      label: t('pages.ai.knowledge.rankFeatureLabel'),
      next: payload.rankFeatureEnabled,
      previous: record.rankFeatureEnabled ?? false,
      rebuild: false,
    },
    {
      label: t('pages.ai.knowledge.defaultOcrModeLabel'),
      next: payload.defaultOcrMode,
      previous: record.defaultOcrMode,
      rebuild: false,
    },
    {
      label: t('pages.ai.knowledge.visualModelLabel'),
      next: payload.visualModelKey,
      previous: record.visualModelKey,
      rebuild: false,
    },
  ];
  for (const item of comparisons) {
    if (sameValue(item.previous, item.next)) {
      continue;
    }
    (item.rebuild ? summary.rebuild : summary.immediate).push(item.label);
  }
  return summary;
}

/** 一次确认说清「改了什么、要付出什么代价」，替代原先串行的两次弹窗 */
async function confirmChanges(changes: ChangeSummary): Promise<boolean> {
  const count = currentRecord.value?.documentCount ?? 0;
  const blocks = [
    h('div', t('pages.ai.knowledge.confirmRebuildIntro', { count })),
    h('div', { class: 'font-medium' }, changes.rebuild.join('、')),
  ];
  if (changes.immediate.length > 0) {
    blocks.push(
      h(
        'div',
        { class: 'mt-1' },
        t('pages.ai.knowledge.confirmImmediateIntro'),
      ),
      h('div', { class: 'font-medium' }, changes.immediate.join('、')),
    );
  }
  return await new Promise<boolean>((resolve) => {
    Modal.confirm({
      title: t('pages.ai.knowledge.confirmSaveTitle'),
      content: h('div', { class: 'flex flex-col gap-2' }, blocks),
      okText: t('pages.ai.knowledge.confirmModify'),
      cancelText: t('pages.common.cancel'),
      onCancel: () => resolve(false),
      onOk: () => resolve(true),
    });
  });
}

async function handleSubmit() {
  try {
    await formRef.value?.validate();
  } catch (error) {
    focusFirstError(error);
    return;
  }
  const payload = buildPayload();
  const changes = collectChanges(payload);
  // 仅重建索引类改动需要确认；只改查询期参数直接保存（与既有行为一致）
  if (currentRecord.value && changes.rebuild.length > 0) {
    if (!(await confirmChanges(changes))) {
      return;
    }
  }
  drawerApi.lock(true);
  try {
    if (currentRecord.value) {
      const update: AiKnowledgeUpdatePayload = {
        ...payload,
        id: currentRecord.value.id,
        version: currentRecord.value.version ?? 1,
      };
      await aiKnowledgeUpdate(update);
      message.success(t('pages.ai.knowledge.saveSuccess'));
    } else {
      const id = await aiKnowledgeAdd(payload);
      // 创建成功的「去上传文档」引导由列表页给出（抽屉内无法跳转标签页）
      emit('created', id);
    }
    markPristine();
    emit('reload');
    await drawerApi.close();
  } catch (caught) {
    if (caught instanceof Error) {
      message.error(caught.message);
    }
  } finally {
    drawerApi.lock(false);
  }
}

async function onBeforeClose(): Promise<boolean> {
  if (!dirty.value) {
    return true;
  }
  return await new Promise<boolean>((resolve) => {
    Modal.confirm({
      title: t('pages.ai.knowledge.discardTitle'),
      content: t('pages.ai.knowledge.discardContent'),
      okText: t('pages.ai.knowledge.discardOk'),
      cancelText: t('pages.ai.knowledge.continueEditing'),
      onCancel: () => resolve(false),
      onOk: () => resolve(true),
    });
  });
}

const [BasicDrawer, drawerApi] = useVbenDrawer({
  // 16 个字段误触遮罩即丢失，代价过高：只允许显式关闭
  closeOnClickModal: false,
  onBeforeClose,
  onConfirm: handleSubmit,
  async onOpenChange(isOpen) {
    if (!isOpen) {
      return null;
    }
    const { record } = drawerApi.getData<{ record?: AiKnowledge | null }>();
    currentRecord.value = record ?? null;
    activeGroups.value = [];
    formData.value = record ? fromRecord(record) : getDefaultValues();
    markPristine();
    // 复用同一实例时清掉上一次打开残留的校验提示
    void nextTick(() => formRef.value?.clearValidate?.());
    drawerApi.drawerLoading(true);
    try {
      await loadModels();
    } finally {
      drawerApi.drawerLoading(false);
    }
    return null;
  },
});
</script>

<template>
  <BasicDrawer :title="title" :size="720">
    <Form ref="formRef" :label-col="LABEL_COL" :model="formData" :rules="rules">
      <div ref="formBodyRef">
        <Divider>{{ $t('pages.ai.knowledge.sectionBasic') }}</Divider>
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
            :rows="2"
            allow-clear
            :placeholder="$t('pages.ai.knowledge.descriptionPlaceholder')"
          />
        </FormItem>

        <Divider>{{ $t('pages.ai.knowledge.sectionModel') }}</Divider>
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
        <div class="grid grid-cols-2 gap-x-4">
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
        </div>

        <Collapse v-model:active-key="activeGroups" ghost size="small">
          <CollapsePanel key="chunking" :header="chunkingTitle" force-render>
            <div class="mb-2 flex items-center justify-between gap-2">
              <span class="text-muted-foreground text-xs">
                {{ $t('pages.ai.knowledge.sizingHint') }}
              </span>
              <Button
                size="small"
                type="link"
                :disabled="chunkingCustomized === 0"
                @click="restoreChunking"
              >
                {{ $t('pages.ai.knowledge.restoreSectionGlobal') }}
              </Button>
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
            <FormItem
              :label="$t('pages.ai.knowledge.metadataSchemaLabel')"
              name="metadataSchemaJson"
              :tooltip="$t('pages.ai.knowledge.metadataSchemaExtra')"
            >
              <TextArea
                v-model:value="formData.metadataSchemaJson"
                :rows="3"
                allow-clear
                :placeholder="
                  $t('pages.ai.knowledge.metadataSchemaPlaceholder')
                "
              />
            </FormItem>
          </CollapsePanel>

          <CollapsePanel key="retrieval" :header="retrievalTitle" force-render>
            <div class="mb-2 flex items-center justify-between gap-2">
              <span class="text-muted-foreground text-xs">
                {{ $t('pages.ai.knowledge.retrievalSectionHint') }}
              </span>
              <Button
                size="small"
                type="link"
                :disabled="retrievalCustomized === 0"
                @click="restoreRetrieval"
              >
                {{ $t('pages.ai.knowledge.restoreSectionGlobal') }}
              </Button>
            </div>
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
          </CollapsePanel>
        </Collapse>
      </div>
    </Form>
  </BasicDrawer>
</template>
