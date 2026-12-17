import type { AiModelType } from '@/api/ai/model/model';
import type { AntdFormRules } from '@/types/form';

import type { InjectionKey } from 'vue';

import type {
  findProviderMeta,
  ProviderModelPreset,
  ProviderPreset,
} from '../provider-presets';
import type { ModelDrawerFormData } from './model-form-rules';
import type { ModelOption } from './use-model-options';

import { inject } from 'vue';

/** 抽屉同树上下文：表单与派生状态由壳统一装配，子分区只读改本区字段 */
export interface ModelDrawerContext {
  apiKeyPlaceholder: string;
  defaultModelDisabled: boolean;
  endpointHint: boolean;
  fallbackSlotOptions: ModelOption[][];
  fallbackSlots: (null | string)[];
  form: ModelDrawerFormData;
  formRules: AntdFormRules<ModelDrawerFormData>;
  hasExistingPresetValues: boolean;
  hasRuntimeOverrides: boolean;
  isChat: boolean;
  isUpdate: boolean;
  modelTypeHint: string;
  modelTypeOptions: ModelOption[];
  presetPanelOpen: boolean;
  presets: ProviderPreset[];
  presetsLoadFailed: boolean;
  presetsLoading: boolean;
  providerOptions: ModelOption[];
  providerPreset: null | ReturnType<typeof findProviderMeta>;
  rerankEndpointHint: string;
  reasoningEffortOptions: ModelOption[];
  reasoningOutputOptions: ModelOption[];
  statusOptions: ModelOption[];
  yesNoOptions: ModelOption[];
  applyPreset: (
    preset: ProviderPreset,
    model: ProviderModelPreset,
    silent?: boolean,
  ) => void;
  handleModelTypeSelect: (next: AiModelType) => void;
  handlePanelApply: (payload: {
    model: ProviderModelPreset;
    preset: ProviderPreset;
  }) => void;
  loadPresets: () => Promise<void>;
  presetIcon: (key?: unknown) => string;
  resolveModelType: (value: unknown) => AiModelType;
  resetRuntimeDefaults: () => void;
  setFallbackSlot: (slot: number, value?: null | string) => void;
}

export const MODEL_DRAWER_KEY: InjectionKey<ModelDrawerContext> = Symbol(
  'mud-admin-model-drawer',
);

/** 分区组件取上下文：缺失即说明挂载点错误，直接失败而不是渲染空表单 */
export function useModelDrawerContext(): ModelDrawerContext {
  const context = inject(MODEL_DRAWER_KEY);
  if (!context) {
    throw new Error('missing ai model drawer context');
  }
  return context;
}
