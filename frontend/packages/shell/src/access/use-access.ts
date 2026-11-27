import { useUserStore } from '@mud/stores';

import { useShell } from '../context';

/**
 * 权限判断。
 *
 * access store 是「每应用一份」的实例（`createAccessStore(runtime.session)`），
 * 因此通过 `createShell` 注入的 `useShell().useAccessStore()` 获取；
 * user store 是 `@mud/stores` 的全局 store，可直接使用。
 */
function useAccess() {
  const { useAccessStore } = useShell();
  const accessStore = useAccessStore();
  const userStore = useUserStore();

  /**
   * 基于角色判断是否有权限
   * @param roles 角色码数组
   */
  function hasAccessByRoles(roles: string[]) {
    const userRoleSet = new Set(userStore.userRoles);
    // 超管角色
    if (userRoleSet.has('superadmin')) {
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
    if (userCodesSet.has('*:*:*')) {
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

export { useAccess };
