import type { AiAgentOption, AiChatId, AiModelOption } from '@mud/contracts/ai';

/** 模型候选项：结构化表达能力、来源与禁用原因，供各端自行渲染 */
export interface AiModelChoiceItem {
  blockedReason: 'no-tools' | null;
  disabled: boolean;
  displayName: string;
  modelKey: string;
  /** 来源：智能体绑定 / 用户偏好 / 系统默认 / 无 */
  source: 'agent' | 'system' | 'user' | null;
  supportsTools: boolean;
  supportsVision: boolean;
}

export interface BuildModelChoicesInput {
  /** 智能体绑定的模型；无智能体作用域时传 null/undefined */
  agentBoundModelKey?: null | string;
  models: AiModelOption[];
  /** 部署存在可用工具时不支持工具的模型不可选 */
  toolRequired: boolean;
  userDefaultModelKey?: null | string;
}

/**
 * 指定智能体绑定的模型；无智能体作用域（id 为空）时返回 undefined。
 */
export function findAgentBoundModelKey(
  agents: AiAgentOption[],
  id: AiChatId | null,
): string | undefined {
  if (id === null || id === undefined) {
    return undefined;
  }
  return agents.find((item) => String(item.agentId) === String(id))?.modelKey;
}

/**
 * 生效模型解析链：本地已选（会话绑定/用户切换）> 智能体绑定 > 用户偏好 >
 * 系统默认 > 列表首个。是覆盖确认、锁定判定与来源标注的共同基准，
 * 三端共用同一份口径，避免各自实现产生漂移。
 */
export function resolveEffectiveModelKey(input: {
  agentBoundModelKey?: null | string;
  chatModelKey?: null | string;
  defaultModelKey?: null | string;
  models: AiModelOption[];
  userDefaultModelKey?: null | string;
}): string | undefined {
  const {
    agentBoundModelKey,
    chatModelKey,
    defaultModelKey,
    models,
    userDefaultModelKey,
  } = input;
  return (
    chatModelKey ||
    agentBoundModelKey ||
    userDefaultModelKey ||
    defaultModelKey ||
    models[0]?.modelKey ||
    undefined
  );
}

/**
 * 组装模型候选（纯函数、无副作用）：
 * - 来源优先级为 智能体绑定 > 用户偏好 > 系统默认，且仅无智能体作用域时才标系统默认；
 * - 智能体绑定模型置顶，其余保持服务端顺序；
 * - 部署需要工具而模型不支持时标记禁用并给出原因。
 */
export function buildModelChoices(
  input: BuildModelChoicesInput,
): AiModelChoiceItem[] {
  const { agentBoundModelKey, models, toolRequired, userDefaultModelKey } =
    input;
  const items = models.map((item): AiModelChoiceItem => {
    let source: AiModelChoiceItem['source'] = null;
    if (agentBoundModelKey && item.modelKey === agentBoundModelKey) {
      source = 'agent';
    } else if (userDefaultModelKey && item.modelKey === userDefaultModelKey) {
      source = 'user';
    } else if (!agentBoundModelKey && item.isDefault) {
      source = 'system';
    }
    const blocked = toolRequired && item.supportsTools === false;
    return {
      blockedReason: blocked ? 'no-tools' : null,
      disabled: blocked,
      displayName: item.displayName,
      modelKey: item.modelKey,
      source,
      supportsTools: item.supportsTools !== false,
      supportsVision: item.supportsVision === true,
    };
  });

  if (agentBoundModelKey) {
    const index = items.findIndex(
      (item) => item.modelKey === agentBoundModelKey,
    );
    if (index > 0) {
      items.unshift(...items.splice(index, 1));
    }
  }
  return items;
}
