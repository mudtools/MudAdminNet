import type { ID } from '@/api/common';

export interface Menu {
  createBy?: any;
  createTime: string;
  updateBy?: any;
  updateTime?: any;
  remark?: any;
  menuId: ID;
  menuName: string;
  /** 国际化键（内置菜单使用；为空表示按中文菜单名展示） */
  i18nKey?: string;
  parentName?: string;
  parentId: ID;
  orderNum: number;
  path: string;
  component?: string;
  query: string;
  isFrame: string;
  isCache: string;
  menuType: string;
  visible: string;
  status: string;
  perms: string;
  icon: string;
  /** 所属域（admin/biz） */
  domain?: string;
  /** 归属业务应用 */
  businessAppId?: ID | null;
  /** 是否移动端入口 */
  mobile?: boolean;
  children: Menu[];
}

/**
 * @description 菜单信息
 * @param label 菜单名称
 */
export interface MenuOption {
  id: ID;
  parentId: ID;
  label: string;
  weight: number;
  children: MenuOption[];
  key: string; // 实际上不存在 ide报错
  menuType: string;
  icon: string;
  /** 权限标识（授权树按权限码搜索） */
  perms?: string;
}

/**
 * @description 菜单返回
 * @param checkedKeys 选中的菜单id
 * @param menus 菜单信息
 */
export interface MenuResp {
  checkedKeys: number[];
  menus: MenuOption[];
}

/**
 * 菜单表单查询
 */
export interface MenuQuery {
  businessAppId?: ID;
  /** 所属域（admin/biz） */
  domain?: string;
  /** 跨列关键词（名称/路由/权限标识/组件） */
  keyword?: string;
  menuName?: string;
  mobile?: boolean;
  status?: string;
  visible?: string;
}
