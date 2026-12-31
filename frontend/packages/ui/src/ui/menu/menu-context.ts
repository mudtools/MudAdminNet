import type { ComputedRef, InjectionKey } from 'vue';

/** 菜单当前激活路径：由 MenuView 提供，子菜单项据此切换激活图标 */
export const menuActivePathKey: InjectionKey<ComputedRef<string>> = Symbol(
  'menuActivePath',
);
