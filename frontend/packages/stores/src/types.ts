import type { Component } from 'vue';
import type { RouteLocationNormalized, RouteRecordRaw } from 'vue-router';

export interface TabDefinition extends RouteLocationNormalized {
  /** 标签页的 key */
  key?: string;
}

export type ExRouteRecordRaw = RouteRecordRaw & {
  parent?: string;
  parents?: string[];
  path?: any;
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
  icon?: Component | string;
  name: string;
  order?: number;
  parent?: string;
  parents?: string[];
  path: string;
  query?: Record<string, string>;
  show?: boolean;
}
