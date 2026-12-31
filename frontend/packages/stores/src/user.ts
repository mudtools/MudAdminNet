import type { BasicUserInfo } from '@mud/foundation';

import { defineStore } from 'pinia';

/** 用户信息：基础契约 + 登录态可选扩展字段（部门、首页路径、手机号） */
export type UserInfo = BasicUserInfo & {
  deptName?: string;
  homePath?: string;
  phoneNumber?: string;
};

interface AccessState {
  /**
   * 用户信息
   */
  userInfo: null | UserInfo;
  /**
   * 用户角色
   */
  userRoles: string[];
}

/**
 * @zh_CN 用户信息相关
 */
export const useUserStore = defineStore('core-user', {
  actions: {
    setUserInfo(userInfo: null | UserInfo) {
      // 设置用户信息
      this.userInfo = userInfo;
      // 设置角色信息
      const roles = userInfo?.roles ?? [];
      this.setUserRoles(roles);
    },
    setUserRoles(roles: string[]) {
      this.userRoles = roles;
    },
  },
  state: (): AccessState => ({
    userInfo: null,
    userRoles: [],
  }),
});
