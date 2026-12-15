<script setup lang="ts">
import type { AiModelType } from '@/api/ai/model/model';
import type { ID } from '@/api/common';
import type { AntdFormRules } from '@/types/form';
import type { FormInstance } from 'antdv-next';

import type {
  AutoFilled,
  ProviderModelPreset,
  ProviderPreset,
} from './provider-presets';

import { computed, h, ref, watch } from 'vue';

import {
  aiModelAdd,
  aiModelInfo,
  aiModelList,
  aiModelPresets,
  aiModelTest,
  aiModelUpdate,
} from '@/api/ai/model';
import { AiModelTypeIcon, AiModelTypeLabel, useVbenDrawer } from '@/components';
import {
  FormAutoComplete,
  FormInput,
  FormInputPassword,
  FormTextArea as TextArea,
} from '@/components/global/form';
import { ModelSelect } from '@/components/model-select';
import { cloneDeep } from '@/utils';
import { getDictOptions } from '@/utils/dict';
import { useBeforeCloseDiff } from '@/utils/popup';
import { ThunderboltOutlined } from '@antdv-next/icons';
import { DictEnum, FORM_LABEL_COL } from '@mud/foundation';
import { IconifyIcon } from '@mud/ui/icons';
import { useI18n } from '@mud/ui/locales';
import {
  Divider,
  Form,
  FormItem,
  InputNumber,
  RadioGroup,
  Select,
} from 'antdv-next';

import AiModelPresetPanel from './ai-model-preset-panel.vue';
import {
  AI_MODEL_TYPE_OPTIONS,
  createAiModelFormValues,
  isLocalEndpoint,
  MAX_FALLBACK_CHAIN,
  normalizeAiModelFormValues,
  normalizeFallbackChain,
  validateAiModelFormValues,
} from './model';
import {
  applyProviderPreset,
  findProviderMeta,
  groupProviderPresets,
  missingVersionSegment,
  presetModelsOfType,
  PROVIDER_KEYS,
  rerankEndpoint,
} from './provider-presets';
import { showTestResult } from './test-result';

const emit = defineEmits<{ reload: [] }>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, number | string>) => string;
};

const isUpdate = ref(false);
const title = computed(() =>
  isUpdate.value ? t('pages.common.edit') : t('pages.common.add'),
);

type FormData = ReturnType<typeof createAiModelFormValues>;

function getDefaultValues(): FormData {
  return createAiModelFormValues();
}

const isChat = computed(() => formData.value.modelType === 'Chat');
const modelTypeHint = computed(() => {
  switch (formData.value.modelType) {
    case 'Embedding': {
      return t('pages.ai.model.typeEmbeddingHint');
    }
    case 'Rerank': {
      return t('pages.ai.model.typeRerankHint');
    }
    default: {
      return t('pages.ai.model.typeChatHint');
    }
  }
});

const formData = ref<FormData>(getDefaultValues());
const formInstance = ref<FormInstance>();

/** 字典选项在 script 内取好，模板里只做绑定（避免模板内多次调用字典工具） */
const yesNoOptions = getDictOptions(DictEnum.SYS_YES_NO);

/** 推理档位/思考输出（与后端 AiReasoningEfforts/AiReasoningOutputs 稳定码一致）。 */
const reasoningEffortOptions = [
  { label: t('pages.ai.model.reasoningEffortNone'), value: 'none' },
  { label: t('pages.ai.model.reasoningEffortLow'), value: 'low' },
  { label: t('pages.ai.model.reasoningEffortMedium'), value: 'medium' },
  { label: t('pages.ai.model.reasoningEffortHigh'), value: 'high' },
  { label: t('pages.ai.model.reasoningEffortExtraHigh'), value: 'extra_high' },
];

const reasoningOutputOptions = [
  { label: t('pages.ai.model.reasoningOutputNone'), value: 'none' },
  { label: t('pages.ai.model.reasoningOutputSummary'), value: 'summary' },
  { label: t('pages.ai.model.reasoningOutputFull'), value: 'full' },
];
const statusOptions = getDictOptions(DictEnum.SYS_NORMAL_DISABLE);

/** 降级模型候选：其它「已启用」的 Chat 模型（后端也会校验存在且启用，这里只做防呆） */
const fallbackOptions = ref<{ label: string; value: string }[]>([]);

/**
 * 降级链槽位视图：数组顺序即降级顺序（第 1 槽最先重试）。
 * 槽位式多选天然有序、无重复，避免 antd 多选框按候选顺序重排导致“顺序丢失”。
 */
const fallbackSlots = computed(() => {
  const chain = formData.value.fallbackChain ?? [];
  return Array.from({ length: MAX_FALLBACK_CHAIN }, (_, index) =>
    index < chain.length ? chain[index] : null,
  );
});

/** 各槽位候选：排除当前模型自身与其它槽已选值，防止重复进入降级链 */
const fallbackSlotOptions = computed(() =>
  fallbackSlots.value.map((_, slot) =>
    fallbackOptions.value.filter(
      (item) =>
        item.value !== formData.value.modelKey &&
        !fallbackSlots.value.some(
          (selected, index) => index !== slot && selected === item.value,
        ),
    ),
  ),
);

/** 写回某一顺位：清空中间槽时后续槽整体前移，保持数组紧凑有序 */
function setFallbackSlot(slot: number, value?: null | string) {
  const next = fallbackSlots.value.map((selected, index) =>
    index === slot ? (value ?? null) : selected,
  );
  formData.value.fallbackChain = next.filter((item): item is string => !!item);
}

async function loadFallbackOptions(selfKey?: string) {
  try {
    const page = await aiModelList({ pageNum: 1, pageSize: 200 });
    fallbackOptions.value = (page?.rows ?? [])
      .filter(
        (item) =>
          item.status === '0' &&
          (item.modelType ?? 'Chat') === 'Chat' &&
          item.modelKey !== selfKey &&
          item.modelKey !== formData.value.modelKey,
      )
      .map((item) => ({
        label: `${item.displayName}（${item.modelKey}）`,
        value: item.modelKey,
      }));
  } catch {
    // 候选拉取失败不阻断表单：手填由后端校验兜底
    fallbackOptions.value = [];
  }
}

/** 可选文本的最大长度规则：与后端列长度一致，避免超长值到数据库层才报错 */
function maxLengthRule(max: number, message: string) {
  return {
    validator: async (_rule: unknown, value: unknown) => {
      if (typeof value === 'string' && value.trim().length > max) {
        throw new Error(message);
      }
    },
  };
}

const formRules = ref<AntdFormRules<FormData>>({
  baseUrl: [
    { required: true, message: t('ui.formRules.required') },
    {
      validator: async (_rule, value) => {
        if (!value) {
          return;
        }
        if (String(value).trim().length > 255) {
          throw new Error(t('pages.ai.model.baseUrlTooLong'));
        }
        if (!/^https?:\/\/\S+/.test(value)) {
          throw new Error(t('pages.ai.model.baseUrlInvalid'));
        }
      },
    },
  ],
  modelKey: [
    { required: true, message: t('ui.formRules.required') },
    {
      validator: async (_rule, value) => {
        if (!value) {
          return;
        }
        // 字符集不设限（可直接用上游模型名，如 teleai/xing4.1-preview:free），
        // 只拦超长；空白/控制字符由后端 ValidateModelKey 兜底。
        if (String(value).trim().length > 50) {
          throw new Error(t('pages.ai.model.modelKeyTooLong'));
        }
      },
    },
  ],
  displayName: [maxLengthRule(100, t('pages.ai.model.displayNameTooLong'))],
  provider: [maxLengthRule(50, t('pages.ai.model.providerTooLong'))],
  modelName: [
    { required: true, message: t('ui.formRules.required') },
    maxLengthRule(100, t('pages.ai.model.modelNameTooLong')),
  ],
  systemPrompt: [maxLengthRule(2000, t('pages.ai.model.systemPromptTooLong'))],
  remark: [maxLengthRule(500, t('pages.ai.model.remarkTooLong'))],
  dimension: [
    {
      validator: async () => {
        const error = validateAiModelFormValues(formData.value).dimension;
        if (error) {
          throw new Error(error);
        }
      },
    },
  ],
  temperature: [
    {
      validator: async () => {
        const error = validateAiModelFormValues(formData.value).temperature;
        if (error) {
          throw new Error(error);
        }
      },
    },
  ],
  topP: [
    {
      validator: async () => {
        const error = validateAiModelFormValues(formData.value).topP;
        if (error) {
          throw new Error(error);
        }
      },
    },
  ],
  maxOutputTokens: [
    {
      validator: async () => {
        const error = validateAiModelFormValues(formData.value).maxOutputTokens;
        if (error) {
          throw new Error(error);
        }
      },
    },
  ],
});

function customFormValueGetter() {
  return JSON.stringify(formData.value);
}

const { onBeforeClose, markInitialized, resetInitialized } = useBeforeCloseDiff(
  {
    initializedGetter: customFormValueGetter,
    currentGetter: customFormValueGetter,
  },
);

// ── 供应商预设（非模态面板；模板仅作输入辅助） ──────────

/** 模板助手面板开关：浮在抽屉左侧，表单与面板可同时操作 */
const presetPanelOpen = ref(false);
/** 上次模板自动填充的标识/展示名/模型名：仍等于它说明用户没手改，可以继续联动 */
const lastAuto = ref<AutoFilled>({
  displayName: '',
  modelKey: '',
  modelName: '',
});
/** 聚合后的模板目录（唯一真源：后端 GET /ai/model/presets） */
const presets = ref<ProviderPreset[]>([]);
const presetsLoading = ref(false);
const presetsLoadFailed = ref(false);

async function loadPresets() {
  presetsLoading.value = true;
  presetsLoadFailed.value = false;
  try {
    const rows = await aiModelPresets();
    presets.value = groupProviderPresets(rows ?? []);
  } catch (error) {
    console.error(error);
    presets.value = [];
    presetsLoadFailed.value = true;
  } finally {
    presetsLoading.value = false;
  }
}
/** 表单已有端点/模型名：面板据此提示"套用会覆盖" */
const hasExistingPresetValues = computed(
  () => !!formData.value.baseUrl?.trim() || !!formData.value.modelName?.trim(),
);

const providerOptions = computed(() =>
  PROVIDER_KEYS.map((key) => ({
    label: t('pages.ai.model.providerOption', {
      label: t(findProviderMeta(key)?.labelKey ?? key),
      key,
    }),
    value: key,
  })),
);

const modelTypeOptions = computed(() =>
  AI_MODEL_TYPE_OPTIONS.map((item) => ({
    label: t(item.label),
    value: item.value,
  })),
);

/** Select 选项值是通用类型，收敛回 AiModelType 后才能交给公共组件 */
function resolveModelType(value: unknown): AiModelType {
  return (
    AI_MODEL_TYPE_OPTIONS.find((item) => item.value === value)?.value ?? 'Chat'
  );
}

/** 预设图标：按 value 反查，未知供应商返回 undefined（不显示图标） */
function findPresetIcon(key?: unknown) {
  return typeof key === 'string' ? findProviderMeta(key)?.icon : undefined;
}

/**
 * 下拉项图标：兜底图标保证每个选项都有占位，避免有/无图标的行高不一致。
 * 下拉项只来自预设，兜底实际不会命中，仅防御未来手写选项。
 */
function presetIcon(key?: unknown) {
  return findPresetIcon(key) ?? 'lucide:box';
}

/** 供应商输入框左侧图标：手填的自建网关没有对应预设，此时不显示图标 */
const providerPreset = computed(() =>
  findProviderMeta(formData.value.provider),
);

function applyPreset(
  preset: ProviderPreset,
  model: ProviderModelPreset,
  silent = false,
) {
  const { next, auto } = applyProviderPreset(
    formData.value,
    preset,
    model,
    lastAuto.value,
    (key) => t(key),
  );
  // 套用即切换用途，并清掉新类型不支持的字段（温度/工具位/维度等），避免"字段残留但后端拒绝"
  formData.value = normalizeAiModelFormValues(
    { ...formData.value, ...next } as FormData,
    model.modelType,
  );
  lastAuto.value = { ...auto };
  formInstance.value?.clearValidate();
  if (!silent) {
    window.message.success(
      t('pages.ai.model.presetApplied', { name: t(preset.labelKey) }),
    );
  }
}

/** 模板面板套用：面板内已完成预览与覆盖提示，这里只把结果写入表单 */
function handlePanelApply(payload: {
  model: ProviderModelPreset;
  preset: ProviderPreset;
}) {
  applyPreset(payload.preset, payload.model);
}

/**
 * 真正切换用途：清理上游模型名与类型参数，避免"对话模型被保存成 Embedding/Rerank"。
 * 标识/展示名仅在仍为模板自动生成值时联动清理，用户手改的保留。
 */
function switchModelType(next: AiModelType) {
  const keepModelKey = formData.value.modelKey !== lastAuto.value.modelKey;
  const keepDisplayName =
    formData.value.displayName !== lastAuto.value.displayName;

  formData.value.modelName = '';
  formData.value.dimension = null;
  if (!keepModelKey) {
    formData.value.modelKey = '';
  }
  if (!keepDisplayName) {
    formData.value.displayName = '';
  }
  lastAuto.value = { displayName: '', modelKey: '', modelName: '' };
  formData.value.modelType = next;
  formInstance.value?.clearValidate();
  window.message.warning(t('pages.ai.model.typeSwitchReset'));
}

/**
 * 类型选择器是受控的（:value 绑表单值），用户取消确认时不会改类型；
 * 已有模型名时先确认，避免误清空后又要重填。
 */
function handleModelTypeSelect(next: AiModelType) {
  if (next === formData.value.modelType) {
    return;
  }
  if (!formData.value.modelName?.trim()) {
    switchModelType(next);
    return;
  }

  window.modal.confirm({
    // 抽屉显式 zIndex 2000，确认框需再高一层
    zIndex: 3000,
    title: t('pages.ai.model.typeSwitchTitle'),
    content: t('pages.ai.model.typeSwitchContent', {
      type: t(
        AI_MODEL_TYPE_OPTIONS.find((item) => item.value === next)?.label ??
          'pages.ai.model.typeChat',
      ),
    }),
    onOk: () => switchModelType(next),
  });
}

// ── 表单联动与提示 ────────────────────────────────────────

/** 停用模型不可设为默认（后端同样拒绝），前端直接禁掉，避免走无效错误路径 */
const defaultModelDisabled = computed(() => formData.value.status === '1');

watch(
  () => formData.value.status,
  (status) => {
    if (status === '1') {
      formData.value.isDefault = 'N';
    }
  },
);

watch(
  () => formData.value.modelType,
  (modelType) => {
    formData.value = normalizeAiModelFormValues(formData.value, modelType);
    formInstance.value?.clearValidate();
  },
);

/** 端点缺版本段（如漏写 /v1）只提示不阻断：自建网关路径可能自定义 */
const endpointHint = computed(
  () =>
    !!formData.value.baseUrl && missingVersionSegment(formData.value.baseUrl),
);

/** Rerank 实际请求地址预览：后端缺省自动补 /rerank，提前让管理员看到落点 */
const rerankEndpointHint = computed(() => {
  if (formData.value.modelType !== 'Rerank') {
    return '';
  }
  const url = rerankEndpoint(formData.value.baseUrl);
  return url ? t('pages.ai.model.rerankEndpointPreview', { url }) : '';
});

/** 是否配置过运行参数：用于显示"恢复默认"入口 */
const hasRuntimeOverrides = computed(
  () =>
    isChat.value &&
    (formData.value.temperature != null ||
      formData.value.topP != null ||
      formData.value.maxOutputTokens != null ||
      formData.value.reasoningEffort != null ||
      formData.value.reasoningOutput != null),
);

/** 一次性恢复运行参数默认值（后端更新语义为 null = 清除） */
function resetRuntimeDefaults() {
  formData.value.temperature = null;
  formData.value.topP = null;
  formData.value.maxOutputTokens = null;
  formData.value.reasoningEffort = null;
  formData.value.reasoningOutput = null;
  formInstance.value?.clearValidate();
  window.message.success(t('pages.ai.model.resetRuntimeDefaultsDone'));
}

/** 公网端点未填密钥：保存前提醒（不阻断，本地/内网仍允许空密钥） */
const needsApiKeyConfirm = computed(
  () =>
    !formData.value.apiKey?.trim() &&
    !formData.value.hasApiKey &&
    !isLocalEndpoint(formData.value.baseUrl),
);

function confirmMissingApiKey(): Promise<boolean> {
  return new Promise((resolve) => {
    window.modal.confirm({
      zIndex: 3000,
      title: t('pages.ai.model.apiKeyMissingTitle'),
      content: t('pages.ai.model.apiKeyMissingContent'),
      onOk: () => resolve(true),
      onCancel: () => resolve(false),
    });
  });
}

/** 编辑时留空表示不修改，提示里带上当前掩码便于确认 */
const apiKeyPlaceholder = computed(() => {
  if (!isUpdate.value) {
    return t('pages.ai.model.apiKeyPlaceholderNew');
  }
  return formData.value.apiKeyMasked
    ? t('pages.ai.model.apiKeyPlaceholderKeepMasked', {
        mask: formData.value.apiKeyMasked,
      })
    : t('pages.ai.model.apiKeyPlaceholderKeep');
});

// ── 连通性测试（保存前测通，不落库） ──────────────────────

const testing = ref(false);

const testDisabled = computed(
  () =>
    testing.value ||
    !formData.value.baseUrl?.trim() ||
    !formData.value.modelName?.trim() ||
    // Embedding 必须带维度才能构造有效的向量请求
    (formData.value.modelType === 'Embedding' &&
      !(Number(formData.value.dimension) > 0)),
);

async function handleTest() {
  testing.value = true;
  try {
    // apiKey 留空 + 带 id：后端复用已存密钥（与"编辑时留空 = 不修改"同义）
    const result = await aiModelTest({
      id: formData.value.id,
      baseUrl: formData.value.baseUrl?.trim(),
      modelName: formData.value.modelName?.trim(),
      apiKey: formData.value.apiKey?.trim() || undefined,
      timeoutSeconds: formData.value.timeoutSeconds,
      modelType: formData.value.modelType,
      dimension: formData.value.dimension ?? undefined,
    });
    showTestResult(result);
  } finally {
    testing.value = false;
  }
}

const [BasicDrawer, drawerApi] = useVbenDrawer({
  // 模板面板浮在抽屉遮罩之上（2020），抽屉必须显式声明层级：
  // 否则 Vben 抽屉会退化为 DOM 顺序，遮罩可能盖住浮层；2000 也让面板内的 Select 下拉（2050）在面板之上。
  zIndex: 2000,
  onBeforeClose,
  onClosed: handleClosed,
  onConfirm: handleConfirm,
  async onOpenChange(isOpen) {
    if (!isOpen) {
      return null;
    }
    drawerApi.drawerLoading(true);

    try {
      const {
        id,
        presetKey: incomingPreset,
        presetType: incomingType,
      } = drawerApi.getData() as {
        id?: ID;
        presetKey?: string;
        presetType?: AiModelType;
      };
      isUpdate.value = !!id;
      // 面板每次打开都从关闭开始：用户需要时再主动呼出，避免误覆盖
      presetPanelOpen.value = false;
      lastAuto.value = { displayName: '', modelKey: '', modelName: '' };
      // 目录与详情/候选并行：目录失败不阻断编辑已有模型（仅面板不可用）
      const presetReady = loadPresets();

      if (isUpdate.value && id) {
        const detail = await aiModelInfo(id);
        formData.value = normalizeAiModelFormValues(
          {
            ...getDefaultValues(),
            ...detail,
            // 编辑时密钥留空 = 不修改（后端显式支持，避免误清空）
            apiKey: '',
            dailyCallLimit: detail.dailyCallLimit ?? 0,
            dailyTokenLimit: detail.dailyTokenLimit ?? 0,
            fallbackChain: normalizeFallbackChain(detail.fallbackChain),
            modelType: detail.modelType ?? 'Chat',
            remark: detail.remark ?? '',
          },
          detail.modelType ?? 'Chat',
        );
      } else {
        formData.value = getDefaultValues();
      }

      // 必须等目录就绪再做自动套用判断：否则空态引导传入的 presetKey 会扑空，
      // 表现为「只有第二次打开抽屉才生效」
      await presetReady;
      if (!isUpdate.value) {
        // 空态引导传入 presetKey + presetType：套用该用途的第一个模板（用户只需补密钥）
        const preset = presets.value.find(
          (item) => item.key === incomingPreset,
        );
        const model =
          presetModelsOfType(preset, incomingType ?? 'Chat')[0] ??
          preset?.models[0];
        if (preset && model) {
          formData.value = normalizeAiModelFormValues(
            { ...formData.value, modelType: model.modelType },
            model.modelType,
          );
          applyPreset(preset, model, true);
        }
      }
      await loadFallbackOptions(formData.value.modelKey);
      await markInitialized();
    } catch (error) {
      // 详情加载失败必须退出 loading 并关闭，否则抽屉会永久转圈
      console.error(error);
      window.message.error(t('pages.ai.model.loadFailed'));
      drawerApi.close();
    } finally {
      drawerApi.drawerLoading(false);
    }
  },
});

async function handleConfirm() {
  try {
    drawerApi.lock(true);
    try {
      await formInstance.value?.validate();
    } catch {
      // antd 校验不通过会 reject：字段下方已标红，这里补一条整体提示，
      // 否则用户看到的是「点了保存没反应」，会误以为已保存
      window.message.warning(t('pages.ai.model.formValidateFailed'));
      return;
    }
    if (needsApiKeyConfirm.value) {
      const proceed = await confirmMissingApiKey();
      if (!proceed) {
        return;
      }
    }
    const data = normalizeAiModelFormValues(
      cloneDeep(formData.value),
      formData.value.modelType,
    );
    await (isUpdate.value ? aiModelUpdate(data) : aiModelAdd(data));
    resetInitialized();
    emit('reload');
    drawerApi.close();
  } catch (error) {
    // 业务码与网络异常由请求层统一提示，这里兜底未预期异常
    console.error(error);
  } finally {
    drawerApi.lock(false);
  }
}

async function handleClosed() {
  presetPanelOpen.value = false;
  formData.value = getDefaultValues();
  formInstance.value?.resetFields();
  resetInitialized();
}
</script>

<template>
  <BasicDrawer :title="title" :size="680">
    <template #extra>
      <a-button
        size="small"
        :type="presetPanelOpen ? 'primary' : 'default'"
        @click="presetPanelOpen = !presetPanelOpen"
      >
        <IconifyIcon class="mr-1 size-3.5" icon="lucide:sparkles" />
        {{ $t('pages.ai.model.presetEntry') }}
      </a-button>
    </template>

    <Form ref="formInstance" :label-col="FORM_LABEL_COL" :model="formData">
      <Divider>{{ $t('pages.ai.model.sectionBasic') }}</Divider>
      <FormItem
        :label="$t('pages.ai.model.modelKeyLabel')"
        name="modelKey"
        :rules="formRules.modelKey"
      >
        <FormInput
          v-model:value="formData.modelKey"
          allow-clear
          class="w-full"
          :maxlength="50"
          :placeholder="$t('pages.ai.model.modelKeyPlaceholder')"
        />
      </FormItem>
      <div class="text-muted-foreground mb-4 pl-[110px] text-xs">
        {{ $t('pages.ai.model.modelKeyHint') }}
      </div>
      <div class="grid grid-cols-2 gap-x-4">
        <FormItem
          :label="$t('pages.ai.model.displayNameLabel')"
          name="displayName"
          :rules="formRules.displayName"
        >
          <FormInput
            v-model:value="formData.displayName"
            allow-clear
            class="w-full"
            :maxlength="100"
            :placeholder="$t('pages.ai.model.displayNamePlaceholder')"
          />
        </FormItem>
        <FormItem
          :label="$t('pages.ai.model.typeLabel')"
          name="modelType"
          :rules="[{ required: true, message: $t('ui.formRules.required') }]"
        >
          <Select
            :value="formData.modelType"
            :options="modelTypeOptions"
            class="w-full"
            @change="handleModelTypeSelect"
          >
            <template #prefix>
              <AiModelTypeIcon :type="formData.modelType" />
            </template>
            <template #optionRender="{ option }">
              <AiModelTypeLabel :type="resolveModelType(option.value)" />
            </template>
          </Select>
        </FormItem>
      </div>
      <div class="text-muted-foreground mb-4 pl-[110px] text-xs">
        {{ modelTypeHint }}
      </div>

      <FormItem
        :label="$t('pages.ai.model.providerLabel')"
        name="provider"
        :rules="formRules.provider"
      >
        <!-- 手输的自建网关没有预设，输入框内不显示图标 -->
        <FormAutoComplete
          v-model:value="formData.provider"
          allow-clear
          class="w-full"
          :maxlength="50"
          :options="providerOptions"
          :placeholder="$t('pages.ai.model.providerPlaceholder')"
        >
          <template #prefix>
            <IconifyIcon
              v-if="providerPreset"
              :icon="presetIcon(formData.provider)"
              class="size-4"
            />
          </template>
          <template #optionRender="{ option }">
            <div class="flex items-center gap-2">
              <IconifyIcon
                class="size-4 shrink-0"
                :icon="presetIcon(option.value)"
              />
              <span class="truncate">{{ option.label ?? option.value }}</span>
            </div>
          </template>
        </FormAutoComplete>
      </FormItem>
      <FormItem
        :label="$t('pages.ai.model.endpointLabel')"
        name="baseUrl"
        :rules="formRules.baseUrl"
      >
        <FormInput
          v-model:value="formData.baseUrl"
          allow-clear
          class="w-full"
          :maxlength="255"
          :placeholder="$t('pages.ai.model.endpointPlaceholder')"
        />
      </FormItem>
      <div v-if="endpointHint" class="mb-4 pl-[110px] text-xs text-orange-500">
        {{ $t('pages.ai.model.endpointHint') }}
      </div>
      <div
        v-if="rerankEndpointHint"
        class="text-muted-foreground mb-4 pl-[110px] text-xs"
      >
        {{ rerankEndpointHint }}
      </div>
      <FormItem
        :label="$t('pages.ai.model.modelNameLabel')"
        name="modelName"
        :rules="formRules.modelName"
      >
        <FormInput
          v-model:value="formData.modelName"
          allow-clear
          class="w-full"
          :maxlength="100"
          :placeholder="$t('pages.ai.model.modelNamePlaceholder')"
        />
      </FormItem>
      <!-- 密钥单独一行：占位提示较长（编辑态还带掩码），半列会挤成省略号 -->
      <FormItem :label="$t('pages.ai.model.apiKeyLabel')" name="apiKey">
        <FormInputPassword
          v-model:value="formData.apiKey"
          allow-clear
          autocomplete="new-password"
          class="w-full"
          :placeholder="apiKeyPlaceholder"
        />
      </FormItem>

      <Divider>{{ $t('pages.ai.model.sectionRuntime') }}</Divider>
      <div v-if="hasRuntimeOverrides" class="-mt-2 mb-3 flex justify-end">
        <a-button size="small" type="link" @click="resetRuntimeDefaults">
          {{ $t('pages.ai.model.resetRuntimeDefaults') }}
        </a-button>
      </div>
      <div class="grid grid-cols-2 gap-x-4">
        <FormItem
          :class="{ 'col-span-2': !isChat }"
          :label="$t('pages.ai.model.timeoutLabel')"
          name="timeoutSeconds"
        >
          <InputNumber
            v-model:value="formData.timeoutSeconds"
            class="w-full"
            :max="600"
            :min="5"
          />
        </FormItem>
        <FormItem
          v-if="isChat"
          :label="$t('pages.ai.model.temperatureLabel')"
          name="temperature"
          :rules="formRules.temperature"
        >
          <InputNumber
            v-model:value="formData.temperature"
            class="w-full"
            :max="2"
            :min="0"
            :precision="2"
            :placeholder="$t('pages.ai.model.useProviderDefault')"
          />
        </FormItem>
        <FormItem
          v-if="isChat"
          :label="$t('pages.ai.model.topPLabel')"
          name="topP"
          :rules="formRules.topP"
        >
          <InputNumber
            v-model:value="formData.topP"
            class="w-full"
            :max="1"
            :min="0.01"
            :precision="2"
            :placeholder="$t('pages.ai.model.topPPlaceholder')"
          />
        </FormItem>
        <FormItem
          v-if="isChat"
          :label="$t('pages.ai.model.maxOutputTokensLabel')"
          name="maxOutputTokens"
          :rules="formRules.maxOutputTokens"
        >
          <InputNumber
            v-model:value="formData.maxOutputTokens"
            class="w-full"
            :min="1"
            :precision="0"
            :placeholder="$t('pages.ai.model.useProviderDefault')"
          />
        </FormItem>
        <FormItem
          v-if="isChat"
          :tooltip="$t('pages.ai.model.contextMessagesHint')"
          :label="$t('pages.ai.model.contextMessagesLabel')"
          name="maxContextMessages"
        >
          <InputNumber
            v-model:value="formData.maxContextMessages"
            class="w-full"
            :max="200"
            :min="0"
          />
        </FormItem>
        <!-- 推理参数单独占满一行两列：嵌在单列里会把 Select 压到只剩箭头、说明文字竖排 -->
        <div v-if="isChat" class="col-span-2 grid grid-cols-2 gap-x-4">
          <FormItem
            :label="$t('pages.ai.model.reasoningEffortLabel')"
            name="reasoningEffort"
            :tooltip="$t('pages.ai.model.reasoningEffortExtra')"
          >
            <Select
              v-model:value="formData.reasoningEffort"
              allow-clear
              class="w-full"
              :options="reasoningEffortOptions"
              :placeholder="$t('pages.ai.model.reasoningEffortPlaceholder')"
            />
          </FormItem>
          <FormItem
            :label="$t('pages.ai.model.reasoningOutputLabel')"
            name="reasoningOutput"
            :tooltip="$t('pages.ai.model.reasoningOutputExtra')"
          >
            <Select
              v-model:value="formData.reasoningOutput"
              allow-clear
              class="w-full"
              :options="reasoningOutputOptions"
              :placeholder="$t('pages.ai.model.reasoningOutputPlaceholder')"
            />
          </FormItem>
        </div>
      </div>
      <template v-if="isChat">
        <FormItem
          :label="$t('pages.ai.model.systemPromptLabel')"
          name="systemPrompt"
          :rules="formRules.systemPrompt"
        >
          <TextArea
            v-model:value="formData.systemPrompt"
            allow-clear
            class="w-full"
            :maxlength="2000"
            :rows="3"
            :placeholder="$t('pages.ai.model.systemPromptPlaceholder')"
          />
        </FormItem>
        <div class="grid grid-cols-2 gap-x-4">
          <FormItem
            :label="$t('pages.ai.model.supportsToolsLabel')"
            name="supportsTools"
          >
            <RadioGroup
              v-model:value="formData.supportsTools"
              button-style="solid"
              :options="yesNoOptions"
              option-type="button"
            />
          </FormItem>
          <FormItem
            :label="$t('pages.ai.model.supportsVisionLabel')"
            name="supportsVision"
          >
            <RadioGroup
              v-model:value="formData.supportsVision"
              button-style="solid"
              :options="yesNoOptions"
              option-type="button"
            />
          </FormItem>
        </div>
      </template>
      <FormItem
        v-else-if="formData.modelType === 'Embedding'"
        :label="$t('pages.ai.model.dimensionLabel')"
        name="dimension"
        :rules="formRules.dimension"
      >
        <InputNumber
          v-model:value="formData.dimension"
          class="w-full"
          :min="1"
          :precision="0"
          :placeholder="$t('pages.ai.model.dimensionPlaceholder')"
        />
      </FormItem>
      <div v-else class="text-muted-foreground mb-4 pl-[110px] text-xs">
        {{ $t('pages.ai.model.rerankHint') }}
      </div>

      <Divider>{{ $t('pages.ai.model.sectionGovernance') }}</Divider>
      <div class="grid grid-cols-2 gap-x-4">
        <template v-if="isChat">
          <FormItem
            :label="$t('pages.ai.model.dailyCallLimitLabel')"
            name="dailyCallLimit"
          >
            <InputNumber
              v-model:value="formData.dailyCallLimit"
              class="w-full"
              :max="100000"
              :min="0"
              :precision="0"
            />
          </FormItem>
          <FormItem
            :label="$t('pages.ai.model.dailyTokenLimitLabel')"
            name="dailyTokenLimit"
          >
            <InputNumber
              v-model:value="formData.dailyTokenLimit"
              class="w-full"
              :max="100000000"
              :min="0"
              :precision="0"
            />
          </FormItem>
        </template>
        <FormItem
          v-if="isChat"
          :label="$t('pages.ai.model.fallbackChainLabel')"
          name="fallbackChain"
        >
          <div class="grid grid-cols-3 gap-x-3">
            <ModelSelect
              v-for="slot in MAX_FALLBACK_CHAIN"
              :key="slot"
              allow-clear
              class="w-full"
              :keep-unavailable="false"
              :options="fallbackSlotOptions[slot - 1]"
              purpose="Chat"
              source="system"
              :placeholder="
                $t('pages.ai.model.fallbackSlotPlaceholder', { slot })
              "
              :value="fallbackSlots[slot - 1]"
              @change="
                (value: string | undefined) =>
                  setFallbackSlot(slot - 1, value ?? null)
              "
            />
          </div>
        </FormItem>
      </div>
      <div v-if="isChat" class="text-muted-foreground mb-4 pl-[110px] text-xs">
        {{ $t('pages.ai.model.dailyLimitHint') }}
      </div>
      <div v-if="isChat" class="text-muted-foreground mb-4 pl-[110px] text-xs">
        {{ $t('pages.ai.model.fallbackChainHint') }}
      </div>

      <Divider>{{ $t('pages.ai.model.sectionStatus') }}</Divider>
      <!-- 启停只有 changeStatus 一条写路径（停用默认模型必须被拒绝），编辑态不再暴露，
           避免"改了抽屉里的状态但不生效"这种静默失效 -->
      <div class="grid grid-cols-2 gap-x-4">
        <FormItem
          v-if="!isUpdate"
          :label="$t('pages.common.status')"
          name="status"
        >
          <RadioGroup
            v-model:value="formData.status"
            button-style="solid"
            :options="statusOptions"
            option-type="button"
          />
        </FormItem>
        <FormItem
          :class="{ 'col-span-2': isUpdate }"
          :label="$t('pages.ai.model.isDefaultLabel')"
          name="isDefault"
        >
          <RadioGroup
            v-model:value="formData.isDefault"
            button-style="solid"
            :disabled="defaultModelDisabled"
            :options="yesNoOptions"
            option-type="button"
          />
        </FormItem>
      </div>
      <div
        v-if="isUpdate"
        class="text-muted-foreground mb-4 pl-[110px] text-xs leading-5"
      >
        {{ $t('pages.ai.model.statusLockedHint') }}
      </div>
      <div
        v-if="defaultModelDisabled"
        class="text-muted-foreground mb-4 pl-[110px] text-xs"
      >
        {{ $t('pages.ai.model.disabledDefaultHint') }}
      </div>
      <FormItem
        :label="$t('pages.ai.model.remarkLabel')"
        name="remark"
        :rules="formRules.remark"
      >
        <TextArea
          v-model:value="formData.remark"
          allow-clear
          class="w-full"
          :maxlength="500"
          :rows="4"
        />
      </FormItem>
    </Form>

    <!-- 测试连接与「确定」同排：测试失败不阻断保存（隔离网络下仍需先落库） -->
    <template #center-footer>
      <a-button
        :disabled="testDisabled"
        :icon="h(ThunderboltOutlined)"
        :loading="testing"
        @click="handleTest"
      >
        {{ $t('pages.ai.model.testConnection') }}
      </a-button>
    </template>

    <AiModelPresetPanel
      v-model:open="presetPanelOpen"
      :has-existing="hasExistingPresetValues"
      :load-failed="presetsLoadFailed"
      :loading="presetsLoading"
      :model-type="formData.modelType"
      :presets="presets"
      @apply="handlePanelApply"
      @retry="loadPresets"
    />
  </BasicDrawer>
</template>
