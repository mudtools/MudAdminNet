import type { AiModelOption } from '@mud/contracts/ai';

/** 模型下拉选项（含来源标注与能力护栏） */
export interface AiModelChoice {
  disabled: boolean;
  label: string;
  value: string;
}

/**
 * 组装模型下拉（PRD DES-01 / DES-03）：
 * - 智能体绑定模型置顶并标注「智能体默认」；
 * - 用户偏好标注「我的默认」；仅在没有智能体作用域时才标注「系统默认」（收敛为两级展示）；
 * - 部署存在可用工具而模型不支持工具时禁用并给出原因。
 */
export function buildModelOptions(input: {
  agentBoundModelKey?: null | string;
  models: AiModelOption[];
  toolRequired: boolean;
  userDefaultModelKey?: null | string;
}): AiModelChoice[] {
  const { agentBoundModelKey, models, toolRequired, userDefaultModelKey } =
    input;
  const options = models.map((item) => {
    let name = item.displayName;
    if (agentBoundModelKey && item.modelKey === agentBoundModelKey) {
      name = `${name}（智能体默认）`;
    } else if (userDefaultModelKey && item.modelKey === userDefaultModelKey) {
      name = `${name}（我的默认）`;
    } else if (!agentBoundModelKey && item.isDefault) {
      name = `${name}（系统默认）`;
    }
    if (item.supportsVision) {
      name = `${name} · 视觉`;
    }
    const blocked = toolRequired && item.supportsTools === false;
    return {
      disabled: blocked,
      label: blocked ? `${name} · 不支持工具` : name,
      value: item.modelKey,
    };
  });

  // 智能体绑定模型置顶，其余保持服务端顺序（PRD 验收 4）
  if (agentBoundModelKey) {
    const index = options.findIndex(
      (item) => item.value === agentBoundModelKey,
    );
    if (index > 0) {
      options.unshift(...options.splice(index, 1));
    }
  }
  return options;
}
