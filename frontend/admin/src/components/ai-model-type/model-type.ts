import type { AiModelType } from '@/api/ai/model/model';

export interface AiModelTypeOption {
  label: string;
  value: AiModelType;
  color: string;
  icon: string;
}

/** 未知类型统一回退到 Chat，避免表格/下拉出现空白图标 */
const DEFAULT_OPTION: AiModelTypeOption = {
  label: 'pages.ai.model.typeChat',
  value: 'Chat',
  color: 'blue',
  icon: 'lucide:bot-message-square',
};

/** AI 模型类型展示元数据：表格、下拉、分段控件共用，避免各处重复定义图标与颜色。 */
export const AI_MODEL_TYPE_OPTIONS: AiModelTypeOption[] = [
  DEFAULT_OPTION,
  {
    label: 'pages.ai.model.typeEmbedding',
    value: 'Embedding',
    color: 'purple',
    icon: 'lucide:brain',
  },
  {
    label: 'pages.ai.model.typeRerank',
    value: 'Rerank',
    color: 'orange',
    icon: 'lucide:chart-column',
  },
];

export function aiModelTypeMeta(type?: AiModelType): AiModelTypeOption {
  return (
    AI_MODEL_TYPE_OPTIONS.find((item) => item.value === type) ?? DEFAULT_OPTION
  );
}

export function aiModelTypeLabelKey(type?: AiModelType): string {
  return aiModelTypeMeta(type).label;
}
