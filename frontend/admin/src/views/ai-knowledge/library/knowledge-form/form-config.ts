import type {
  AiKnowledgeOcrMode,
  AiKnowledgePayload,
} from '@/api/ai/knowledge/model';
import type { AntdFormRules } from '@/types/form';

import type { KnowledgeTranslator } from './model';
import type { KnowledgeOption } from './types';

import { computed } from 'vue';

import { getDictOptions } from '@/utils/dict';
import { DictEnum } from '@mud/foundation';

import {
  AUTO_QUESTIONS_OPTIONS,
  CHUNKING_PRESET_ITEMS,
  CLAIM_FILTER_OPTIONS,
  PARENT_CHILD_OPTIONS,
  VECTOR_ONLY_OPTIONS,
} from './fields';

/**
 * 下拉选项与表单校验规则：字段常量集中在 fields.ts，翻译在打开抽屉时注入，
 * 避免组合式函数重复维护同一批文案键。
 */
export function createKnowledgeOptions(t: KnowledgeTranslator) {
  const presetOptions = computed<KnowledgeOption[]>(() =>
    CHUNKING_PRESET_ITEMS.map((item) => ({
      label: t(item.labelKey),
      value: item.value,
    })),
  );
  const autoQuestionsOptions = computed<KnowledgeOption[]>(() =>
    AUTO_QUESTIONS_OPTIONS.map((item) => ({
      label: t(item.labelKey),
      value: item.value,
    })),
  );
  const parentChildOptions = computed<KnowledgeOption[]>(() =>
    PARENT_CHILD_OPTIONS.map((item) => ({
      label: t(item.labelKey),
      value: item.value,
    })),
  );
  const vectorOnlyOptions = computed<KnowledgeOption[]>(() =>
    VECTOR_ONLY_OPTIONS.map((item) => ({
      label: t(item.labelKey),
      value: item.value,
    })),
  );
  const claimFilterOptions = computed<KnowledgeOption[]>(() =>
    CLAIM_FILTER_OPTIONS.map((item) => ({
      label: t(item.labelKey),
      value: item.value,
    })),
  );
  // 解析档位取值与后端 AiKnowledgeOcrMode 一致，选项统一取自字典，避免文案双源
  const ocrModeOptions = computed<KnowledgeOption<AiKnowledgeOcrMode>[]>(
    () =>
      getDictOptions(
        DictEnum.AI_KNOWLEDGE_OCR_MODE,
      ) as KnowledgeOption<AiKnowledgeOcrMode>[],
  );
  return {
    autoQuestionsOptions,
    claimFilterOptions,
    ocrModeOptions,
    parentChildOptions,
    presetOptions,
    vectorOnlyOptions,
  };
}

export function createKnowledgeFormRules(t: KnowledgeTranslator) {
  return computed<AntdFormRules<AiKnowledgePayload>>(() => ({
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
}
