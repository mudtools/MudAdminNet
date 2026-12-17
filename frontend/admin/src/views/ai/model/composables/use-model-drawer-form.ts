import type { AiModelType } from '@/api/ai/model/model';
import type { FormInstance } from 'antdv-next';

import type { ComputedRef, Ref } from 'vue';

import type {
  AutoFilled,
  ProviderModelPreset,
  ProviderPreset,
} from '../provider-presets';
import type { ModelDrawerFormData } from './model-form-rules';

import { computed, reactive, ref, watch } from 'vue';

import { aiModelTest } from '@/api/ai/model';
import { useI18n } from '@mud/ui/locales';

import {
  AI_MODEL_TYPE_OPTIONS,
  createAiModelFormValues,
  isLocalEndpoint,
  normalizeAiModelFormValues,
} from '../model';
import {
  applyProviderPreset,
  findProviderMeta,
  missingVersionSegment,
  rerankEndpoint,
} from '../provider-presets';
import { showTestResult } from '../test-result';
import {
  createModelFormRules,
  reasoningEffortOptions,
  reasoningOutputOptions,
} from './model-form-rules';
import { useFallbackChain } from './use-fallback-chain';

interface UseModelDrawerFormDeps {
  formInstance: Ref<FormInstance | undefined>;
  isUpdate: Ref<boolean>;
}

/** 表单状态、规则、联动与预设套用：抽屉壳只装配，不重复实现 */
export function useModelDrawerForm(deps: UseModelDrawerFormDeps) {
  const { t } = useI18n() as unknown as {
    t: (key: string, params?: Record<string, number | string>) => string;
  };

  const form = reactive<ModelDrawerFormData>(createAiModelFormValues());
  const formRules = createModelFormRules(t, () => form);

  const isChat: ComputedRef<boolean> = computed(
    () => form.modelType === 'Chat',
  );
  const modelTypeHint = computed(() => {
    switch (form.modelType) {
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

  const fallback = useFallbackChain(form);

  /** 上次模板自动填充的标识/展示名/模型名：仍等于它说明用户没手改 */
  const lastAuto = ref<AutoFilled>({
    displayName: '',
    modelKey: '',
    modelName: '',
  });

  function applyPreset(
    preset: ProviderPreset,
    model: ProviderModelPreset,
    silent = false,
  ) {
    const { next, auto } = applyProviderPreset(
      form,
      preset,
      model,
      lastAuto.value,
      (key) => t(key),
    );
    // 套用即切换用途，并清掉新类型不支持的字段，避免字段残留被后端拒绝
    Object.assign(
      form,
      normalizeAiModelFormValues({ ...form, ...next }, model.modelType),
    );
    lastAuto.value = { ...auto };
    deps.formInstance.value?.clearValidate();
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

  const providerPreset = computed(() => findProviderMeta(form.provider));

  /**
   * 真正切换用途：清理上游模型名与类型参数。
   * 标识/展示名仅在仍为模板自动生成值时联动清理，用户手改的保留。
   */
  function switchModelType(next: AiModelType) {
    const keepModelKey = form.modelKey !== lastAuto.value.modelKey;
    const keepDisplayName = form.displayName !== lastAuto.value.displayName;

    form.modelName = '';
    form.dimension = null;
    if (!keepModelKey) {
      form.modelKey = '';
    }
    if (!keepDisplayName) {
      form.displayName = '';
    }
    lastAuto.value = { displayName: '', modelKey: '', modelName: '' };
    form.modelType = next;
    deps.formInstance.value?.clearValidate();
    window.message.warning(t('pages.ai.model.typeSwitchReset'));
  }

  /** 类型选择器受控；已有模型名时先确认，避免误清空后又要重填 */
  function handleModelTypeSelect(next: AiModelType) {
    if (next === form.modelType) {
      return;
    }
    if (!form.modelName?.trim()) {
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

  /** 停用模型不可设为默认（后端同样拒绝），前端直接禁掉 */
  const defaultModelDisabled = computed(() => form.status === '1');

  watch(
    () => form.status,
    (status) => {
      if (status === '1') {
        form.isDefault = 'N';
      }
    },
  );

  watch(
    () => form.modelType,
    (modelType) => {
      Object.assign(form, normalizeAiModelFormValues(form, modelType));
      deps.formInstance.value?.clearValidate();
    },
  );

  /** 端点缺版本段（如漏写 /v1）只提示不阻断 */
  const endpointHint = computed(
    () => !!form.baseUrl && missingVersionSegment(form.baseUrl),
  );

  /** Rerank 实际请求地址预览：后端缺省自动补 /rerank */
  const rerankEndpointHint = computed(() => {
    if (form.modelType !== 'Rerank') {
      return '';
    }
    const url = rerankEndpoint(form.baseUrl);
    return url ? t('pages.ai.model.rerankEndpointPreview', { url }) : '';
  });

  /** 是否配置过运行参数：用于显示“恢复默认”入口 */
  const hasRuntimeOverrides = computed(
    () =>
      isChat.value &&
      (form.temperature != null ||
        form.topP != null ||
        form.maxOutputTokens != null ||
        form.reasoningEffort != null ||
        form.reasoningOutput != null),
  );

  /** 一次性恢复运行参数默认值（后端更新语义为 null = 清除） */
  function resetRuntimeDefaults() {
    form.temperature = null;
    form.topP = null;
    form.maxOutputTokens = null;
    form.reasoningEffort = null;
    form.reasoningOutput = null;
    deps.formInstance.value?.clearValidate();
    window.message.success(t('pages.ai.model.resetRuntimeDefaultsDone'));
  }

  /** 公网端点未填密钥：保存前提醒（不阻断，本地/内网仍允许空密钥） */
  const needsApiKeyConfirm = computed(
    () =>
      !form.apiKey?.trim() && !form.hasApiKey && !isLocalEndpoint(form.baseUrl),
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
    if (!deps.isUpdate.value) {
      return t('pages.ai.model.apiKeyPlaceholderNew');
    }
    return form.apiKeyMasked
      ? t('pages.ai.model.apiKeyPlaceholderKeepMasked', {
          mask: form.apiKeyMasked,
        })
      : t('pages.ai.model.apiKeyPlaceholderKeep');
  });

  const testing = ref(false);

  const testDisabled = computed(
    () =>
      testing.value ||
      !form.baseUrl?.trim() ||
      !form.modelName?.trim() ||
      // Embedding 必须带维度才能构造有效的向量请求
      (form.modelType === 'Embedding' && !(Number(form.dimension) > 0)),
  );

  async function handleTest() {
    testing.value = true;
    try {
      // apiKey 留空 + 带 id：后端复用已存密钥（与“编辑时留空 = 不修改”同义）
      const result = await aiModelTest({
        id: form.id,
        baseUrl: form.baseUrl?.trim(),
        apiKey: form.apiKey?.trim() || undefined,
        dimension: form.dimension ?? undefined,
        modelName: form.modelName?.trim(),
        modelType: form.modelType,
        timeoutSeconds: form.timeoutSeconds,
      });
      showTestResult(result);
    } finally {
      testing.value = false;
    }
  }

  return {
    ...fallback,
    apiKeyPlaceholder,
    reasoningEffortOptions: reasoningEffortOptions(t),
    reasoningOutputOptions: reasoningOutputOptions(t),
    applyPreset,
    defaultModelDisabled,
    endpointHint,
    form,
    formRules,
    handleModelTypeSelect,
    handlePanelApply,
    handleTest,
    hasRuntimeOverrides,
    isChat,
    lastAuto,
    modelTypeHint,
    needsApiKeyConfirm,
    confirmMissingApiKey,
    providerPreset,
    resetRuntimeDefaults,
    rerankEndpointHint,
    testDisabled,
    testing,
  };
}
