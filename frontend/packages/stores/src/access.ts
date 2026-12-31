import type { RuntimeSession, RuntimeTokenPayload } from '@mud/core';

import type { RouteRecordRaw } from 'vue-router';

import type { MenuRecordRaw } from './types.js';

import { defineStore } from 'pinia';

type AccessToken = null | string;

interface AccessState {
  accessCodes: string[];
  accessMenus: MenuRecordRaw[];
  accessRoutes: RouteRecordRaw[];
  accessToken: AccessToken;
  isAccessChecked: boolean;
  /** 空值表示未锁屏；非空即为当前锁屏口令，避免与 isLockScreen 布尔字段双源不一致 */
  lockScreenPassword?: string;
  loginExpired: boolean;
}

export function createAccessStore(session: RuntimeSession) {
  return defineStore('core-access', {
    actions: {
      /**
       * 登录 / 换票 / 续期成功后落地完整令牌集合。
       *
       * access_token 与 refresh_token 必须一起写：只存 access_token 的端侧会在
       * `active_timeout`（管理端 30 分钟）到点后无条件被踢回登录页。
       */
      applyLoginResult(payload: RuntimeTokenPayload) {
        session.applyLoginResult(payload);
        this.accessToken = session.accessToken;
      },
      getMenuByPath(path: string) {
        function findMenu(
          menus: MenuRecordRaw[],
          menuPath: string,
        ): MenuRecordRaw | undefined {
          for (const menu of menus) {
            if (menu.path === menuPath) {
              return menu;
            }
            if (menu.children) {
              const matched = findMenu(menu.children, menuPath);
              if (matched) {
                return matched;
              }
            }
          }
        }
        return findMenu(this.accessMenus, path);
      },
      lockScreen(password: string) {
        this.lockScreenPassword = password;
      },

      setAccessCodes(codes: string[]) {
        this.accessCodes = codes;
      },
      setAccessMenus(menus: MenuRecordRaw[]) {
        this.accessMenus = menus;
      },
      setAccessRoutes(routes: RouteRecordRaw[]) {
        this.accessRoutes = routes;
      },
      setAccessToken(token: AccessToken) {
        session.setAccessToken(token);
        this.accessToken = token;
      },
      setIsAccessChecked(isAccessChecked: boolean) {
        this.isAccessChecked = isAccessChecked;
      },
      setLoginExpired(loginExpired: boolean) {
        this.loginExpired = loginExpired;
      },
      /**
       * 令牌被静默续期（含其他标签轮换）后把 store 与运行时对齐。
       * SSE / 推送连接监听的是这里的 accessToken，不同步就会拿旧令牌重连并被服务端拒绝。
       */
      syncAccessToken() {
        this.accessToken = session.accessToken;
      },
      unlockScreen() {
        this.lockScreenPassword = undefined;
      },
      verifyLockScreenPassword(password: string) {
        return (
          this.lockScreenPassword !== undefined &&
          this.lockScreenPassword === password
        );
      },
    },
    getters: {
      isLockScreen: (state: AccessState): boolean =>
        state.lockScreenPassword !== undefined,
    },
    persist: {
      // 锁屏口令只留在内存：持久化等于把口令明文写进 localStorage，
      // 刷新后因口令丢失又会永久锁死。
      pick: ['accessCodes'],
    },
    state: (): AccessState => ({
      accessCodes: [],
      accessMenus: [],
      accessRoutes: [],
      accessToken: session.accessToken,
      isAccessChecked: false,
      lockScreenPassword: undefined,
      loginExpired: false,
    }),
  });
}
