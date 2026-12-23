/**
 * 业务表单发起视图注册表（视图层）。
 *
 * 键为规范化后的业务表单路由，值为发起抽屉内复用的业务表单视图组件；
 * 未登记的业务表单由发起中心回退到路由跳转，保持既有兜底能力。
 * 路由键统一来自 `@mud/workflow/core` 常量，避免在视图层硬编码业务路由字面量。
 */
import type { Component } from 'vue';

import {
  LEAVE_START_FORM_ROUTE,
  normalizeBusinessFormPath,
} from '../../core/index.js';
import LeaveStartView from '../leave/LeaveStartView.vue';

const BUSINESS_START_FORMS = new Map<string, Component>();

function registerStartForm(route: string, component: Component): void {
  const key = normalizeBusinessFormPath(route);
  if (key) BUSINESS_START_FORMS.set(key, component);
}

registerStartForm(LEAVE_START_FORM_ROUTE, LeaveStartView);

/** 按业务表单路由解析发起抽屉内可复用的视图组件；未登记返回 undefined。 */
export function resolveBusinessStartForm(
  formPath: null | string | undefined,
): Component | undefined {
  if (!formPath) return undefined;
  const key = normalizeBusinessFormPath(formPath);
  return key ? BUSINESS_START_FORMS.get(key) : undefined;
}
