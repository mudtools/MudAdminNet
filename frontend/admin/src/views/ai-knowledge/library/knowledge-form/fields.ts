import type { KnowledgeFieldDescriptor } from './types';

/** 与后端 Domain/AiKnowledgeChunkSizing 的取值域保持一致，仅用于输入框即时约束 */
export const CHUNK_TARGET_MIN = 100;
export const CHUNK_TARGET_MAX = 8000;

/** 分块预设选项：与后端 AiKnowledgeChunkingPresets 的可固化值对齐（dsl 是管线种类，不作库级预设） */
export const CHUNKING_PRESET_ITEMS = [
  { labelKey: 'pages.ai.knowledge.presetPaper', value: 'paper' },
  { labelKey: 'pages.ai.knowledge.presetLaws', value: 'laws' },
  { labelKey: 'pages.ai.knowledge.presetTable', value: 'table' },
  {
    labelKey: 'pages.ai.knowledge.presetPresentation',
    value: 'presentation',
  },
  { labelKey: 'pages.ai.knowledge.presetOne', value: 'one' },
  { labelKey: 'pages.ai.knowledge.presetQa', value: 'qa' },
  { labelKey: 'pages.ai.knowledge.presetOutline', value: 'outline' },
  { labelKey: 'pages.ai.knowledge.presetSummary', value: 'summary' },
  { labelKey: 'pages.ai.knowledge.presetEnriched', value: 'enriched' },
  { labelKey: 'pages.ai.knowledge.presetPicture', value: 'picture' },
  { labelKey: 'pages.ai.knowledge.presetEmail', value: 'email' },
  { labelKey: 'pages.ai.knowledge.presetManual', value: 'manual' },
] as const;

/** 自动生成问题三态：null 表示沿用全局开关 */
export const AUTO_QUESTIONS_OPTIONS = [
  { labelKey: 'pages.ai.knowledge.autoQuestionsInherit', value: 'inherit' },
  { labelKey: 'pages.ai.knowledge.autoQuestionsOn', value: 'on' },
  { labelKey: 'pages.ai.knowledge.autoQuestionsOff', value: 'off' },
] as const;

/** 父子分块三态：null 表示沿用全局配置 */
export const PARENT_CHILD_OPTIONS = [
  { labelKey: 'pages.ai.knowledge.parentChildInherit', value: 'inherit' },
  { labelKey: 'pages.ai.knowledge.parentChildOn', value: 'on' },
  { labelKey: 'pages.ai.knowledge.parentChildOff', value: 'off' },
] as const;

/** Claim Filter 三态：null 表示沿用全局总开关（默认关闭） */
export const CLAIM_FILTER_OPTIONS = [
  { labelKey: 'pages.ai.knowledge.claimFilterInherit', value: 'inherit' },
  { labelKey: 'pages.ai.knowledge.claimFilterOn', value: 'on' },
  { labelKey: 'pages.ai.knowledge.claimFilterOff', value: 'off' },
] as const;

/** 纯向量三态：null 表示沿用全局混合检索开关 */
export const VECTOR_ONLY_OPTIONS = [
  { labelKey: 'pages.ai.knowledge.vectorOnlyInherit', value: 'inherit' },
  { labelKey: 'pages.ai.knowledge.vectorOnlyOn', value: 'on' },
  { labelKey: 'pages.ai.knowledge.vectorOnlyOff', value: 'off' },
] as const;

/** 默认解析档位：留空沿用系统默认（Enhanced） */
export const OCR_MODE_ITEMS = [
  { labelKey: 'pages.ai.knowledge.ocrModeBasic', value: 'Basic' },
  { labelKey: 'pages.ai.knowledge.ocrModeEnhanced', value: 'Enhanced' },
  { labelKey: 'pages.ai.knowledge.ocrModeVision', value: 'Vision' },
] as const;

/**
 * 知识库表单字段描述表：默认值、回显、payload、折叠分组、重建影响与计数方式
 * 的唯一事实来源；模板只按区域渲染，不再逐字段重复这些口径。
 */
export const KNOWLEDGE_FIELDS: KnowledgeFieldDescriptor[] = [
  {
    area: 'basic',
    changeLabelKey: '',
    defaultValue: '',
    from: 'raw',
    key: 'name',
    payload: 'trimmedText',
    rebuild: false,
    trackChange: false,
  },
  {
    area: 'basic',
    changeLabelKey: '',
    defaultValue: null,
    from: 'nullFallback',
    key: 'description',
    payload: 'trimmedOrNull',
    rebuild: false,
    trackChange: false,
  },
  {
    area: 'basic',
    changeLabelKey: 'pages.ai.knowledge.embeddingModel',
    changeOrder: 0,
    defaultValue: '',
    from: 'raw',
    key: 'embeddingModelKey',
    payload: 'raw',
    rebuild: true,
    trackChange: true,
  },
  {
    area: 'basic',
    changeLabelKey: 'pages.ai.knowledge.rerankFieldLabel',
    changeOrder: 8,
    defaultValue: null,
    from: 'nullFallback',
    key: 'rerankModelKey',
    payload: 'emptyToNull',
    rebuild: false,
    trackChange: true,
  },
  {
    area: 'chunking',
    changeLabelKey: 'pages.ai.knowledge.chunkTargetLabel',
    changeOrder: 1,
    countValue: 'self',
    defaultValue: null,
    from: 'nullFallback',
    key: 'chunkTargetChars',
    payload: 'nullableNumber',
    rebuild: true,
    trackChange: true,
  },
  {
    area: 'chunking',
    changeLabelKey: 'pages.ai.knowledge.chunkOverlapLabel',
    changeOrder: 2,
    countValue: 'self',
    defaultValue: null,
    from: 'nullFallback',
    key: 'chunkOverlapChars',
    payload: 'nullableNumber',
    rebuild: true,
    trackChange: true,
  },
  {
    area: 'chunking',
    changeLabelKey: 'pages.ai.knowledge.metadataSchemaLabel',
    changeOrder: 5,
    countValue: 'trimmed',
    defaultValue: null,
    from: 'nullFallback',
    key: 'metadataSchemaJson',
    payload: 'trimmedOrNull',
    rebuild: true,
    trackChange: true,
  },
  {
    area: 'chunking',
    changeLabelKey: 'pages.ai.knowledge.chunkingPresetLabel',
    changeOrder: 3,
    countValue: 'self',
    defaultValue: null,
    from: 'nullFallback',
    key: 'chunkingPreset',
    payload: 'emptyToNull',
    rebuild: true,
    trackChange: true,
  },
  {
    area: 'chunking',
    changeLabelKey: 'pages.ai.knowledge.chunkOverlapPercentLabel',
    changeOrder: 4,
    countValue: 'self',
    defaultValue: null,
    from: 'nullFallback',
    key: 'chunkOverlapPercent',
    payload: 'nullableNumber',
    rebuild: true,
    trackChange: true,
  },
  {
    area: 'chunking',
    changeLabelKey: 'pages.ai.knowledge.autoQuestionsLabel',
    changeOrder: 6,
    countValue: 'self',
    defaultValue: null,
    from: 'nullFallback',
    key: 'autoQuestions',
    payload: 'nullableBoolean',
    rebuild: true,
    trackChange: true,
  },
  {
    area: 'chunking',
    changeLabelKey: 'pages.ai.knowledge.parentChildLabel',
    changeOrder: 7,
    countValue: 'self',
    defaultValue: null,
    from: 'nullFallback',
    key: 'parentChild',
    payload: 'nullableBoolean',
    rebuild: true,
    trackChange: true,
  },
  {
    area: 'retrieval',
    changeLabelKey: 'pages.ai.knowledge.vectorWeightLabel',
    changeOrder: 9,
    countValue: 'self',
    defaultValue: null,
    from: 'nullFallback',
    key: 'vectorSimilarityWeight',
    payload: 'nullableNumber',
    rebuild: false,
    trackChange: true,
  },
  {
    area: 'retrieval',
    changeLabelKey: 'pages.ai.knowledge.vectorOnlyLabel',
    changeOrder: 10,
    countValue: 'self',
    defaultValue: null,
    from: 'nullFallback',
    key: 'vectorOnly',
    payload: 'nullableBoolean',
    rebuild: false,
    trackChange: true,
  },
  {
    area: 'retrieval',
    changeLabelKey: 'pages.ai.knowledge.rankFeatureLabel',
    changeOrder: 11,
    countValue: 'ifTrueOn',
    defaultValue: false,
    from: 'falseFallback',
    key: 'rankFeatureEnabled',
    payload: 'falseBoolean',
    rebuild: false,
    trackChange: true,
  },
  {
    area: 'retrieval',
    changeLabelKey: 'pages.ai.knowledge.claimFilterLabel',
    changeOrder: 14,
    countValue: 'self',
    defaultValue: null,
    from: 'nullFallback',
    key: 'claimFilterEnabled',
    payload: 'nullableBoolean',
    rebuild: false,
    trackChange: true,
  },
  {
    area: 'basic',
    changeLabelKey: 'pages.ai.knowledge.defaultOcrModeLabel',
    changeOrder: 12,
    defaultValue: null,
    from: 'nullFallback',
    key: 'defaultOcrMode',
    payload: 'nullableString',
    rebuild: false,
    trackChange: true,
  },
  {
    area: 'basic',
    changeLabelKey: 'pages.ai.knowledge.visualModelLabel',
    changeOrder: 13,
    defaultValue: null,
    from: 'nullFallback',
    key: 'visualModelKey',
    payload: 'emptyToNull',
    rebuild: false,
    trackChange: true,
  },
];
