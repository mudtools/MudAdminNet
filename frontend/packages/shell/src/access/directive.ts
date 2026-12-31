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

/** 元素被隐藏时占据原位置的注释占位节点，权限恢复时原位还原。 */
const placeholders = new WeakMap<Element, Comment>();

function isAccessible(
  binding: DirectiveBinding<string | string[]>,
  accessStore: AccessStore,
): boolean {
  const value = binding.value;
  if (!value) {
    return true;
  }

  const { hasAccessByCodes, hasAccessByRoles } =
    createAccessChecker(accessStore);
  const authMethod =
    binding.arg === 'role' ? hasAccessByRoles : hasAccessByCodes;

  const values = Array.isArray(value) ? value : [value];

  return authMethod(values);
}

function applyAccess(
  el: Element,
  binding: DirectiveBinding<string | string[]>,
  accessStore: AccessStore,
) {
  const allowed = isAccessible(binding, accessStore);
  const placeholder = placeholders.get(el);
  if (allowed) {
    if (placeholder?.parentNode) {
      placeholder.parentNode.replaceChild(el, placeholder);
      placeholders.delete(el);
    }
    return;
  }
  if (!el.parentNode || placeholder?.parentNode) {
    return;
  }
  const marker = document.createComment('v-access');
  el.parentNode.replaceChild(marker, el);
  placeholders.set(el, marker);
}

export function registerAccessDirective(
  app: App,
  useAccessStore: () => AccessStore,
) {
  app.directive('access', {
    mounted: (el: Element, binding: DirectiveBinding<string | string[]>) => {
      applyAccess(el, binding, useAccessStore());
    },
    unmounted: (el: Element) => {
      const placeholder = placeholders.get(el);
      placeholders.delete(el);
      placeholder?.remove();
    },
    updated: (el: Element, binding: DirectiveBinding<string | string[]>) => {
      applyAccess(el, binding, useAccessStore());
    },
  } satisfies Directive);
}
