import type { BaseEntity, ID } from '@/api/common';

/** 提示词资产；Version 用于修改/删除时的乐观锁校验。 */
export interface AiPrompt extends BaseEntity {
  id: ID;
  promptKey: string;
  name: string;
  content: string;
  remark?: null | string;
  version?: null | number;
}

export type AiPromptPayload = Partial<AiPrompt>;

export interface AiPromptDeletePayload {
  ids: ID[];
  versions: number[];
}
