import type { AiModelOption } from '@mud/contracts/ai';
import type { AiModelChoiceItem } from '@mud/core/ai';

import { buildModelChoices } from '@mud/core/ai';

/** 模型下拉选项（含来源标注与能力护栏） */
export interface AiModelChoice {
  disabled: boolean;
  label: string;
  value: string;
}

/**
 * 组装模型下拉（PC 端文案层）：
 * - 智能体绑定模型置顶并标注「智能体默认」；
 * - 用户偏好标注「我的默认」；仅在没有智能体作用域时才标注「系统默认」（收敛为两级展示）；
 * - 部署存在可用工具而模型不支持工具时禁用并给出原因。
 *
 * 结构、来源优先级与置顶口径由 `@mud/core/ai` 统一提供，本函数只做 label 组装，
 * 使 PC 与 APP 共用同一份模型选择逻辑。
 */
export function buildModelOptions(input: {
  agentBoundModelKey?: null | string;
  models: AiModelOption[];
  toolRequired: boolean;
  userDefaultModelKey?: null | string;
}): AiModelChoice[] {
  return buildModelChoices(input).map((item: AiModelChoiceItem) => {
    let name = item.displayName;
    if (item.source === 'agent') {
      name = `${name}（智能体默认）`;
    } else if (item.source === 'user') {
      name = `${name}（我的默认）`;
    } else if (item.source === 'system') {
      name = `${name}（系统默认）`;
    }
    if (item.supportsVision) {
      name = `${name} · 视觉`;
    }
    return {
      disabled: item.disabled,
      label: item.disabled ? `${name} · 不支持工具` : name,
      value: item.modelKey,
    };
  });
}
