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
  isLockScreen: boolean;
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
        this.isLockScreen = true;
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
        this.isLockScreen = false;
        this.lockScreenPassword = undefined;
      },
    },
    persist: {
      // 锁屏状态与口令只留在内存：持久化等于把口令明文写进 localStorage，
      // 而只持久化 isLockScreen 又会在刷新后因口令丢失而永久锁死。
      pick: ['accessCodes'],
    },
    state: (): AccessState => ({
      accessCodes: [],
      accessMenus: [],
      accessRoutes: [],
      accessToken: session.accessToken,
      isAccessChecked: false,
      isLockScreen: false,
      lockScreenPassword: undefined,
      loginExpired: false,
    }),
  });
}
