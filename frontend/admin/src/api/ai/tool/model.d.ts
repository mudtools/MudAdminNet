import type { ID } from '@/api/common';

/** 工具来源大类代码（与后端 AiToolCategories 一致） */
export type AiToolCategoryCode =
  | 'agent'
  | 'builtin'
  | 'business'
  | 'information'
  | 'mcp'
  | 'retrieval'
  | 'sandbox'
  | 'skill';

/** 角色授权状态：enabled 生效 / disabled 已停用 / missing 已删除 */
export type AiToolRoleGrantState = 'disabled' | 'enabled' | 'missing';

/** 工具已授权角色明细 */
export interface AiToolRoleGrantItem {
  roleId: ID;
  roleName?: null | string;
  state: string;
}

/** AI 工具（管理端；与后端 AiToolItem 对应） */
export interface AiToolItem {
  /** 稳定运行时调用标识（旧称工具名） */
  name: string;
  /** 工具显示名（面向使用者的产品名称） */
  displayName: string;
  /** 工具说明 */
  description: string;
  /** 来源大类代码 */
  categoryCode: string;
  /** 展示用效果类型；为空表示未归类，不展示效果标签 */
  effectKind?: null | string;
  /** 来源内部分组键（如 MCP 服务 ID） */
  groupKey?: null | string;
  /** 来源内部分组名（如 MCP 服务名） */
  groupName?: null | string;
  /** 内部授权主键（授权键） */
  toolKey: string;
  /** 是否需按角色授权（内置为 false，其余默认为 true） */
  requiresGrant: boolean;
  /** 已授权角色明细（含停用与已删除角色） */
  roleGrants: AiToolRoleGrantItem[];
}

/** 角色选项（长整型 ID 全局按字符串下发，避免 JS 精度丢失） */
export interface AiToolRoleOption {
  id: ID;
  code?: null | string;
  name: string;
}

/** 工具清单结果 */
export interface AiToolListResult {
  items: AiToolItem[];
}

/** 批量差集授权单工具条目（增量语义：只加/减指定角色） */
export interface AiToolGrantDeltaItem {
  toolKey: string;
  addRoleIds?: ID[] | null;
  removeRoleIds?: ID[] | null;
}

/** 批量差集授权结果 */
export interface AiToolGrantDeltaResult {
  changedToolCount: number;
  addedCount: number;
  removedCount: number;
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
