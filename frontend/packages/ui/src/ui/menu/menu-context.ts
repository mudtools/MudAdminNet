import type { ComputedRef, InjectionKey } from 'vue';

/** 菜单当前激活路径：由 MenuView 提供，子菜单项据此切换激活图标 */
export const menuActivePathKey: InjectionKey<ComputedRef<string>> =
  Symbol('menuActivePath');

/** 菜单层级深度：由 MenuView 提供 0，子菜单递归时递增，用于区分一级/二级样式 */
export const menuDepthKey: InjectionKey<number> = Symbol('menuDepth');
