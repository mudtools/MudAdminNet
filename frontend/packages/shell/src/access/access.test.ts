/* eslint-disable vue/one-component-per-file -- 测试集中定义轻量权限组件替身。 */
import type { App, Directive } from 'vue';

import type { AccessStore } from './use-access';

import { createApp, h, withDirectives } from 'vue';

import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import { AccessControl, registerAccessDirective } from './index';

const mocks = vi.hoisted(() => ({
  accessCodes: [] as string[],
  userRoles: [] as string[],
}));

vi.mock('@mud/stores', () => ({
  useUserStore: () => ({ userRoles: mocks.userRoles }),
}));

vi.mock('../context', () => ({
  useShell: () => ({
    useAccessStore: () =>
      ({ accessCodes: mocks.accessCodes }) as unknown as AccessStore,
  }),
}));

const apps: ReturnType<typeof createApp>[] = [];

function createAccessStore() {
  return { accessCodes: mocks.accessCodes } as unknown as AccessStore;
}

function getRegisteredDirective() {
  const directives = new Map<string, Directive>();
  const app = {
    directive: (name: string, directive: Directive) => {
      directives.set(name, directive);
    },
  } as unknown as App;
  registerAccessDirective(app, createAccessStore);
  const directive = directives.get('access');
  if (!directive) throw new Error('未注册 access 指令');
  return directive;
}

function mountDirective(value: string, arg: 'code' | 'role') {
  const directive = getRegisteredDirective();
  const root = document.createElement('div');
  document.body.append(root);
  const app = createApp({
    setup() {
      return () =>
        withDirectives(h('button', { type: 'button' }, '受控操作'), [
          [directive, value, arg],
        ]);
    },
  });
  app.mount(root);
  apps.push(app);
  return root;
}

function mountAccessControl(codes?: string[], type?: 'code' | 'role') {
  const root = document.createElement('div');
  document.body.append(root);
  const app = createApp({
    setup() {
      return () =>
        h(
          AccessControl,
          { codes, type },
          { default: () => h('button', { type: 'button' }, '受控操作') },
        );
    },
  });
  app.mount(root);
  apps.push(app);
  return root;
}

beforeEach(() => {
  mocks.accessCodes = ['user:edit'];
  mocks.userRoles = ['role-user'];
});

afterEach(() => {
  for (const app of apps.splice(0)) app.unmount();
  document.body.replaceChildren();
});

describe('registerAccessDirective', () => {
  it.each([
    { allowed: true, arg: 'code', value: 'user:edit' },
    { allowed: false, arg: 'code', value: 'user:delete' },
    { allowed: true, arg: 'role', value: 'role-user' },
    { allowed: false, arg: 'role', value: 'role-admin' },
  ] as const)(
    '$arg 权限值为 $value 时，$allowed 保留 DOM',
    ({ allowed, arg, value }) => {
      const root = mountDirective(value, arg);
      const button = root.querySelector('button');

      if (allowed) {
        expect(button?.textContent).toBe('受控操作');
      } else {
        expect(button).toBeNull();
        expect(root.textContent).toBe('');
      }
    },
  );
});

describe('AccessControl', () => {
  it('未声明权限码时直接渲染默认插槽', () => {
    const root = mountAccessControl();

    expect(root.querySelector('button')?.textContent).toBe('受控操作');
  });

  it.each([
    { allowed: true, codes: ['user:edit'], type: 'code' },
    { allowed: false, codes: ['user:delete'], type: 'code' },
    { allowed: true, codes: ['role-user'], type: 'role' },
    { allowed: false, codes: ['role-admin'], type: 'role' },
  ] as const)(
    '$type 权限值为 $codes 时，$allowed 渲染默认插槽',
    ({ allowed, codes, type }) => {
      const root = mountAccessControl([...codes], type);
      const button = root.querySelector('button');

      if (allowed) {
        expect(button?.textContent).toBe('受控操作');
      } else {
        expect(button).toBeNull();
        expect(root.textContent).toBe('');
      }
    },
  );
});
