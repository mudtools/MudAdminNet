import type { Component } from 'vue';
import type { RouteLocationNormalized, RouteRecordRaw } from 'vue-router';

export interface TabDefinition extends RouteLocationNormalized {
  /** 标签页的 key */
  key?: string;
}

export type ExRouteRecordRaw = RouteRecordRaw & {
  parent?: string;
  parents?: string[];
};

export interface MenuRecordBadgeRaw {
  badge?: string;
  badgeType?: 'dot' | 'normal';
  badgeVariants?: 'destructive' | 'primary' | string;
}

export interface MenuRecordRaw extends MenuRecordBadgeRaw {
  activeIcon?: string;
  children?: MenuRecordRaw[];
  disabled?: boolean;
  /** 一级菜单分组标识（侧栏分组标题渲染用；仅顶级记录携带） */
  group?: string;
  icon?: Component | string;
  name: string;
  order?: number;
  parent?: string;
  parents?: string[];
  path: string;
  query?: Record<string, string>;
  show?: boolean;
}
