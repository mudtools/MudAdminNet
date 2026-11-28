/**
 * 全局权限指令，用于组件级细粒度权限控制。
 *
 * 指令钩子不在组件 setup 上下文中，无法通过 inject 取得 shell 依赖，
 * 因此由应用组合根注册时显式传入 access store。
 *
 * @example v-access:role="[ROLE_NAME]" 或 v-access:role="ROLE_NAME"
 * @example v-access:code="[ROLE_CODE]" 或 v-access:code="ROLE_CODE"
 */
import type { App, Directive, DirectiveBinding } from 'vue';

import type { AccessStore } from './use-access';

import { createAccessChecker } from './use-access';

function isAccessible(
  el: Element,
  binding: DirectiveBinding<string | string[]>,
  accessStore: AccessStore,
) {
  const value = binding.value;
  if (!value) return;

  const { hasAccessByCodes, hasAccessByRoles } =
    createAccessChecker(accessStore);
  const authMethod =
    binding.arg === 'role' ? hasAccessByRoles : hasAccessByCodes;

  const values = Array.isArray(value) ? value : [value];

  if (!authMethod(values)) {
    el?.remove();
  }
}

export function registerAccessDirective(
  app: App,
  useAccessStore: () => AccessStore,
) {
  app.directive('access', {
    mounted: (el: Element, binding: DirectiveBinding<string | string[]>) => {
      isAccessible(el, binding, useAccessStore());
    },
  } satisfies Directive);
}
