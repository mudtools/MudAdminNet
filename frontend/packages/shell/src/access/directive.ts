/**
 * 全局权限指令，用于组件级细粒度权限控制。
 *
 * @example v-access:role="[ROLE_NAME]" 或 v-access:role="ROLE_NAME"
 * @example v-access:code="[ROLE_CODE]" 或 v-access:code="ROLE_CODE"
 */
import type { App, Directive, DirectiveBinding } from 'vue';

import { useAccess } from './use-access';

function isAccessible(
  el: Element,
  binding: DirectiveBinding<string | string[]>,
) {
  const { hasAccessByCodes, hasAccessByRoles } = useAccess();

  const value = binding.value;
  if (!value) return;
  const authMethod =
    binding.arg === 'role' ? hasAccessByRoles : hasAccessByCodes;

  const values = Array.isArray(value) ? value : [value];

  if (!authMethod(values)) {
    el?.remove();
  }
}

const authDirective: Directive = {
  mounted: (el: Element, binding: DirectiveBinding<string | string[]>) => {
    isAccessible(el, binding);
  },
};

export function registerAccessDirective(app: App) {
  app.directive('access', authDirective);
}
