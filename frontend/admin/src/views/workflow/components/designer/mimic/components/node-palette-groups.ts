import type { InsertKind } from '@mud/workflow/core';

/** 节点调色板分组配置：默认组只暴露高频三件套，其余节点收进高级分组。 */
export interface PaletteItemDef {
  kind: InsertKind;
  labelKey: string;
  tipKey: string;
}

export interface PaletteGroupDef {
  key: string;
  labelKey: string;
  /** 高级分组默认收起，需显式展开 */
  advanced?: boolean;
  items: readonly PaletteItemDef[];
}

const item = (kind: InsertKind, name: string): PaletteItemDef => ({
  kind,
  labelKey: `pages.workflow.mimic.nodePalette.items.${name}.label`,
  tipKey: `pages.workflow.mimic.nodePalette.items.${name}.tip`,
});

export const ADVANCED_GROUP_KEY = 'advanced';

/** 与「最近使用」本地存储同域，避免引入新的存储键体系。 */
export const ADVANCED_STORAGE_KEY = 'workflow-designer:palette-advanced';

export const PALETTE_GROUPS: readonly PaletteGroupDef[] = [
  {
    key: 'common',
    labelKey: 'pages.workflow.mimic.nodePalette.groups.common',
    items: [
      item('approval', 'approval'),
      item('cc', 'cc'),
      item('serial', 'serial'),
    ],
  },
  {
    key: ADVANCED_GROUP_KEY,
    labelKey: 'pages.workflow.mimic.nodePalette.groups.advanced',
    advanced: true,
    items: [
      item('recipient', 'recipient'),
      item('parallel', 'parallel'),
      item('inclusive', 'inclusive'),
      item('decision', 'decision'),
      item('automation', 'automation'),
      item('subProcess', 'subProcess'),
    ],
  },
];

/** 调色板声明的全部插入类型，供「最近使用」校验与单测对齐 InsertKind。 */
export function paletteKinds(
  groups: readonly PaletteGroupDef[] = PALETTE_GROUPS,
): InsertKind[] {
  return groups.flatMap((group) => group.items.map((entry) => entry.kind));
}

export function isAdvancedKind(
  kind: InsertKind,
  groups: readonly PaletteGroupDef[] = PALETTE_GROUPS,
): boolean {
  return groups.some(
    (group) =>
      group.advanced === true &&
      group.items.some((entry) => entry.kind === kind),
  );
}

/**
 * 搜索时忽略折叠态，保证高级节点始终可被关键词命中；
 * 无关键词时按高级分组的展开状态过滤。
 */
export function visiblePaletteGroups(
  keyword: string,
  advancedOpen: boolean,
  groups: readonly PaletteGroupDef[] = PALETTE_GROUPS,
): readonly PaletteGroupDef[] {
  if (keyword.trim().length > 0) return groups;
  return groups.filter((group) => !group.advanced || advancedOpen);
}

export function hasAdvancedGroup(
  groups: readonly PaletteGroupDef[] = PALETTE_GROUPS,
): boolean {
  return groups.some((group) => group.advanced === true);
}

export function readAdvancedOpen(): boolean {
  try {
    return localStorage.getItem(ADVANCED_STORAGE_KEY) === '1';
  } catch {
    return false;
  }
}

export function writeAdvancedOpen(open: boolean): void {
  try {
    localStorage.setItem(ADVANCED_STORAGE_KEY, open ? '1' : '0');
  } catch {
    // 本地存储不可用时忽略展开态记忆
  }
}
