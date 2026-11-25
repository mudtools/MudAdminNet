/** AI 工具（管理端；与后端 AiToolItem 对应） */
export interface AiToolItem {
  /** 工具名 */
  name: string;
  /** 工具说明 */
  description: string;
  /** 来源：内置 / 业务 / MCP */
  source: string;
  /** 是否需按角色授权（内置与 MCP 为 false） */
  requiresGrant: boolean;
  /** 已授权角色 ID（空 = 仅超级管理员可见） */
  roleIds: number[];
}

/** 角色选项 */
export interface AiToolRoleOption {
  id: number;
  name: string;
}

/** 工具清单结果 */
export interface AiToolListResult {
  items: AiToolItem[];
  roles: AiToolRoleOption[];
}
