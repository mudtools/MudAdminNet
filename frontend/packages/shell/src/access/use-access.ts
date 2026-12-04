import type { createAccessStore } from '@mud/stores';

import { ALL_PERMISSION_CODE, SUPERADMIN_ROLE_KEY } from '@mud/foundation';
import { useUserStore } from '@mud/stores';

import { useShell } from '../context';

type AccessStore = ReturnType<ReturnType<typeof createAccessStore>>;

/**
 * 构建权限判断函数。
 *
 * access store 是「每应用一份」的实例（`createAccessStore(runtime.session)`），
 * 因此调用方需显式传入；user store 是 `@mud/stores` 的全局 store，可直接使用。
 */
function createAccessChecker(accessStore: AccessStore) {
  const userStore = useUserStore();

  /**
   * 基于角色判断是否有权限
   * @param roles 角色码数组
   */
  function hasAccessByRoles(roles: string[]) {
    const userRoleSet = new Set(userStore.userRoles);
    // 超管角色
    if (userRoleSet.has(SUPERADMIN_ROLE_KEY)) {
      return true;
    }
    const intersection = roles.filter((item) => userRoleSet.has(item));
    return intersection.length > 0;
  }

  /**
   * 基于权限码判断是否有权限
   * @param codes 权限码数组
   */
  function hasAccessByCodes(codes: string[]) {
    const userCodesSet = new Set(accessStore.accessCodes);
    // 管理员权限
    if (userCodesSet.has(ALL_PERMISSION_CODE)) {
      return true;
    }
    const intersection = codes.filter((item) => userCodesSet.has(item));
    return intersection.length > 0;
  }

  return {
    hasAccessByCodes,
    hasAccessByRoles,
  };
}

/**
 * 在组件 setup 中使用：access store 由应用组合根经 `createShell` 注入。
 */
function useAccess() {
  const { useAccessStore } = useShell();
  return createAccessChecker(useAccessStore());
}

export { type AccessStore, createAccessChecker, useAccess };
