import type { AiModelType } from '@/api/ai/model/model';

import type { ComputedRef } from 'vue';

import type { ProviderPreset } from '../provider-presets';
import type { ModelDrawerFormData } from './model-form-rules';

import { computed, ref } from 'vue';

import { aiModelPresets } from '@/api/ai/model';
import { getDictOptions } from '@/utils/dict';
import { DictEnum } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';

import { AI_MODEL_TYPE_OPTIONS } from '../model';
import {
  findProviderMeta,
  groupProviderPresets,
  PROVIDER_KEYS,
} from '../provider-presets';

export interface ModelOption {
  label: string;
  value: string;
}

/** 选项与预设目录：与表单状态解耦，只在打开抽屉/重试时加载 */
export function useModelOptions(form: ModelDrawerFormData) {
  const { t } = useI18n() as unknown as {
    t: (key: string, params?: Record<string, number | string>) => string;
  };

  const yesNoOptions = getDictOptions(DictEnum.SYS_YES_NO);
  const statusOptions = getDictOptions(DictEnum.SYS_NORMAL_DISABLE);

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
      AI_MODEL_TYPE_OPTIONS.find((item) => item.value === value)?.value ??
      'Chat'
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

  /** 表单已有端点/模型名：面板据此提示“套用会覆盖” */
  const hasExistingPresetValues: ComputedRef<boolean> = computed(
    () => !!form.baseUrl?.trim() || !!form.modelName?.trim(),
  );

  return {
    findPresetIcon,
    hasExistingPresetValues,
    loadPresets,
    modelTypeOptions,
    presetIcon,
    presets,
    presetsLoadFailed,
    presetsLoading,
    providerOptions,
    resolveModelType,
    statusOptions,
    yesNoOptions,
  };
}
