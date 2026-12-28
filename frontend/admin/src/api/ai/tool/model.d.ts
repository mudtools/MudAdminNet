import type { ID } from '@/api/common';

/** AI 工具（管理端；与后端 AiToolItem 对应） */
export interface AiToolItem {
  /** 工具名（运行时调用标识） */
  name: string;
  /** 工具显示名（面向使用者的产品名称） */
  displayName: string;
  /** 工具说明 */
  description: string;
  /** 来源：内置 / 业务 / MCP */
  source: string;
  /** 稳定授权键，用于行标识与授权保存 */
  toolKey: string;
  /** 是否需按角色授权（内置为 false，业务与 MCP 为 true） */
  requiresGrant: boolean;
  /** 已授权角色 ID（需授权工具为空时仅超级管理员可见） */
  roleIds: ID[];
}

/** 角色选项（长整型 ID 全局按字符串下发，避免 JS 精度丢失） */
export interface AiToolRoleOption {
  id: ID;
  name: string;
}

/** 工具清单结果 */
export interface AiToolListResult {
  items: AiToolItem[];
  roles: AiToolRoleOption[];
}

/** 编排节点普通工具候选（后端已剔除 MCP / 子智能体 / 技能工具，value 取 name） */
export interface AiToolOptionItem {
  name: string;
  displayName: string;
  description: string;
  source: string;
  requiresGrant: boolean;
  writesData: boolean;
}

export interface AiToolOptionListResult {
  items: AiToolOptionItem[];
}
