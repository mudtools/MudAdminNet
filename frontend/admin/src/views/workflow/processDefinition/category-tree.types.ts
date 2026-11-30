/**
 * 流程分类树节点「⋯」菜单可提供的操作。
 * 由调用页面按业务上下文与权限码裁剪，组件本身不感知权限。
 */
export type CategoryTreeAction =
  'create-child' | 'remove' | 'rename' | 'start-scope';
