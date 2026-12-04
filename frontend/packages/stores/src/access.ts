import type { RuntimeSession } from '@mud/core';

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
