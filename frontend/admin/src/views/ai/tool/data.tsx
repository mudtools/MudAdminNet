import type { AiToolItem, AiToolRoleOption } from '@/api/ai/tool/model';
import type { ID } from '@/api/common';
import type { VxeGridProps } from 'vxe-table';

/** 图标按来源区分：内置能力 / 业务能力 / 外部 MCP */
export function toolIcon(toolKey: string) {
  if (toolKey.startsWith('mcp:')) {
    return 'lucide:plug';
  }
  if (toolKey.startsWith('builtin:')) {
    return 'lucide:sparkles';
  }
  return 'lucide:wrench';
}

/** 来源标签配色，与图标同口径（按稳定授权键前缀判定，不依赖展示文案） */
export function toolSourceColor(toolKey: string) {
  if (toolKey.startsWith('mcp:')) {
    return 'purple';
  }
  if (toolKey.startsWith('builtin:')) {
    return 'blue';
  }
  return 'cyan';
}

/** 来源筛选值到稳定授权键前缀的映射，不依赖展示文案 */
export function filterTools(items: AiToolItem[], query: Record<string, any>) {
  const keyword = String(query.keyword ?? '')
    .trim()
    .toLowerCase();
  const source = String(query.source ?? '').trim();
  const requiresGrant = query.requiresGrant;
  return items.filter((item) => {
    if (source && !item.toolKey.startsWith(`${source}:`)) {
      return false;
    }
    if (
      requiresGrant !== undefined &&
      requiresGrant !== '' &&
      String(item.requiresGrant) !== String(requiresGrant)
    ) {
      return false;
    }
    if (!keyword) {
      return true;
    }
    return [item.displayName, item.name, item.toolKey, item.description].some(
      (text) => (text ?? '').toLowerCase().includes(keyword),
    );
  });
}

/** 角色 ID → 角色名，表格与卡片共用 */
export function roleNameMapOf(roles: AiToolRoleOption[]) {
  return new Map<ID, string>(roles.map((role) => [role.id, role.name]));
}

/** 可见范围文案：内置工具对所有登录用户开放，业务与 MCP 工具按角色授权 */
export function toolScopeText(
  row: AiToolItem,
  roleNameMap: Map<ID, string>,
  t: (key: string) => string,
) {
  if (!row.requiresGrant) {
    return t('pages.ai.tool.allLoggedInUsers');
  }
  if (row.roleIds.length === 0) {
    return t('pages.ai.tool.superAdminOnly');
  }
  return row.roleIds
    .map((id) => roleNameMap.get(id) ?? `#${id}`)
    .join(t('pages.ai.tool.roleSeparator'));
}

/** 「工具标识」「可见范围」「操作」依赖页面内的格式化与权限指令，走模板插槽 */
export const columns: VxeGridProps['columns'] = [
  { type: 'seq', title: 'pages.common.serial', width: 60, align: 'center' },
  {
    title: 'pages.ai.tool.toolDisplayName',
    field: 'displayName',
    minWidth: 180,
    showOverflow: true,
  },
  {
    title: 'pages.ai.tool.toolIdentifier',
    field: 'toolKey',
    minWidth: 200,
    showOverflow: true,
    slots: { default: 'toolIdentifier' },
  },
  {
    title: 'pages.ai.tool.description',
    field: 'description',
    minWidth: 320,
    showOverflow: true,
  },
  {
    title: 'pages.ai.tool.source',
    field: 'source',
    width: 100,
    align: 'center',
  },
  {
    title: 'pages.ai.tool.visibleScope',
    field: 'roleIds',
    minWidth: 220,
    slots: { default: 'roles' },
  },
  {
    title: 'pages.ai.tool.type',
    field: 'requiresGrant',
    width: 100,
    align: 'center',
    slots: { default: 'requiresGrant' },
  },
  {
    title: 'pages.common.action',
    field: 'action',
    fixed: 'right',
    width: 120,
    resizable: false,
    slots: { default: 'action' },
  },
];
