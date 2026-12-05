import type { VxeGridProps } from 'vxe-table';

/** 「可见范围」「操作」依赖页面内的角色数据与权限指令，走模板插槽 */
export const columns: VxeGridProps['columns'] = [
  { type: 'seq', title: 'pages.common.serial', width: 60, align: 'center' },
  {
    title: 'pages.ai.tool.toolName',
    field: 'name',
    minWidth: 200,
    showOverflow: true,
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
