import type { VxeGridProps } from 'vxe-table';

/** 来源大类固定语义图标：不再全部兜底成扳手 */
const CATEGORY_ICONS: Record<string, string> = {
  builtin: 'lucide:sparkles',
  business: 'lucide:wrench',
  mcp: 'lucide:plug',
  skill: 'lucide:puzzle',
  retrieval: 'lucide:book-open',
  information: 'lucide:globe',
  sandbox: 'lucide:terminal',
  agent: 'lucide:bot',
};

export function toolIcon(categoryCode?: null | string) {
  return CATEGORY_ICONS[categoryCode ?? ''] ?? 'lucide:wrench';
}

/**
 * 工具表格列：工具名称 / 工具标识 / 来源 / 授权策略 / 已授权角色 / 说明 / 操作。
 * 行主键为 toolKey；勾选列由页面按写权限动态前置。
 */
export const columns: VxeGridProps['columns'] = [
  {
    align: 'center',
    title: 'pages.common.serial',
    type: 'seq',
    width: 60,
  },
  {
    field: 'displayName',
    minWidth: 200,
    showOverflow: true,
    slots: { default: 'toolName' },
    title: 'pages.ai.tool.table.toolName',
  },
  {
    field: 'name',
    minWidth: 200,
    showOverflow: true,
    slots: { default: 'toolIdentifier' },
    title: 'pages.ai.tool.table.toolIdentifier',
  },
  {
    align: 'center',
    field: 'categoryCode',
    slots: { default: 'source' },
    title: 'pages.ai.tool.table.source',
    width: 120,
  },
  {
    align: 'center',
    field: 'requiresGrant',
    slots: { default: 'grantPolicy' },
    title: 'pages.ai.tool.table.grantPolicy',
    width: 120,
  },
  {
    field: 'roleGrants',
    minWidth: 240,
    slots: { default: 'roles' },
    title: 'pages.ai.tool.table.grantedRoles',
  },
  {
    field: 'description',
    minWidth: 300,
    showOverflow: true,
    title: 'pages.ai.tool.table.description',
  },
  {
    align: 'center',
    field: 'action',
    fixed: 'right',
    resizable: false,
    slots: { default: 'action' },
    title: 'pages.common.action',
    width: 160,
  },
];
