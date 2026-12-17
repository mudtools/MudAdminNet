import type { AiAgentOption, AiChatId } from '@mud/contracts/ai';

/** 指定智能体的绑定模型（无智能体作用域时为 undefined，走默认模型链） */
export function findAgentBoundModelKey(
  agents: AiAgentOption[],
  id: AiChatId | null,
): string | undefined {
  if (id === null || id === undefined) {
    return undefined;
  }
  return agents.find((item) => String(item.agentId) === String(id))?.modelKey;
}
