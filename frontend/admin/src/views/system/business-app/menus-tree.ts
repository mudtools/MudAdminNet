import type { ID } from '@/api/common';
import type { Menu } from '@/api/system/menu/model';

export interface BusinessAppMenuNode {
  children?: BusinessAppMenuNode[];
  disableCheckbox: boolean;
  id: string;
  label: string;
  menu: Menu;
}

export interface BusinessAppMenuText {
  /** 停用菜单文案（参数为菜单名） */
  disabled: (name: string) => string;
  /** 已归属其他应用文案（参数为菜单名） */
  ownedByOther: (name: string) => string;
}

const identityText: BusinessAppMenuText = {
  disabled: (name) => name,
  ownedByOther: (name) => name,
};

/**
 * 构建业务应用菜单树：
 * - 停用或归属其他应用的节点不可勾选，并向子树传播禁用；
 * - 停用祖先保留为路径节点（仅上下文，不可选）；
 * - 未归属公共目录可正常复用。
 */
export function buildBusinessAppMenuTree(
  menus: Menu[],
  appId?: ID,
  text?: Partial<BusinessAppMenuText>,
): BusinessAppMenuNode[] {
  const labels: BusinessAppMenuText = { ...identityText, ...text };
  const nodeById = new Map<string, BusinessAppMenuNode>();
  for (const menu of menus) {
    const id = String(menu.menuId);
    nodeById.set(id, {
      children: [],
      disableCheckbox: false,
      id,
      label: menu.menuName,
      menu,
    });
  }

  const roots: BusinessAppMenuNode[] = [];
  for (const node of nodeById.values()) {
    const parent = nodeById.get(String(node.menu.parentId));
    if (parent) {
      (parent.children ??= []).push(node);
    } else {
      roots.push(node);
    }
  }

  const applyState = (node: BusinessAppMenuNode, ancestorDisabled: boolean) => {
    const foreignOwned =
      node.menu.businessAppId != null &&
      String(node.menu.businessAppId) !== String(appId);
    const disabled =
      ancestorDisabled || foreignOwned || node.menu.status !== '0';
    node.disableCheckbox = disabled;
    if (foreignOwned) {
      node.label = labels.ownedByOther(node.menu.menuName);
    } else if (node.menu.status !== '0') {
      node.label = labels.disabled(node.menu.menuName);
    }
    for (const child of node.children ?? []) {
      applyState(child, disabled);
    }
  };

  const prune = (nodes: BusinessAppMenuNode[]) => {
    for (const node of nodes) {
      node.children = node.children?.length ? node.children : undefined;
      if (node.children) {
        prune(node.children);
      }
    }
  };

  prune(roots);
  for (const node of roots) {
    applyState(node, false);
  }
  return roots;
}

export function collectDisabledMenuIds(nodes: BusinessAppMenuNode[]): string[] {
  const ids: string[] = [];
  const walk = (list: BusinessAppMenuNode[]) => {
    for (const node of list) {
      if (node.disableCheckbox) {
        ids.push(node.id);
      }
      if (node.children) {
        walk(node.children);
      }
    }
  };
  walk(nodes);
  return ids;
}

export function filterSelectableMenuIds(
  keys: string[],
  disabledIds: string[],
): string[] {
  return keys
    .map(String)
    .filter((key) => /^[1-9]\d*$/.test(key) && !disabledIds.includes(key));
}

export function isMenuSelectionDirty(
  current: string[],
  initial: string[],
): boolean {
  const currentKeys = [...current].sort();
  const initialKeys = [...initial].sort();
  return (
    currentKeys.length !== initialKeys.length ||
    currentKeys.some((key, index) => key !== initialKeys[index])
  );
}

/** 已发布应用必须保留至少一个入口；草稿/下架允许清空 */
export function canSaveMenuSelection(
  status: string | undefined,
  selectedCount: number,
): boolean {
  return !(status === 'published' && selectedCount === 0);
}
