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
      pick: ['accessCodes', 'isLockScreen', 'lockScreenPassword'],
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
