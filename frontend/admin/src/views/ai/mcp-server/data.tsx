import type { VxeGridProps } from 'vxe-table';

export const columns: VxeGridProps['columns'] = [
  { type: 'checkbox', width: 60 },
  { type: 'seq', title: 'pages.common.serial', width: 50, align: 'center' },
  { title: 'pages.ai.mcpServer.nameLabel', field: 'name', width: 140 },
  {
    title: 'pages.ai.mcpServer.endpointLabel',
    field: 'endpoint',
    width: 260,
    minWidth: 180,
    showOverflow: true,
  },
  {
    title: 'pages.ai.mcpServer.descriptionLabel',
    field: 'description',
    width: 180,
    showOverflow: true,
  },
  {
    title: 'pages.ai.mcpServer.headerNamesColumn',
    field: 'headerNames',
    width: 210,
    slots: { default: 'headerNames' },
  },
  {
    title: 'pages.ai.mcpServer.statusLabel',
    field: 'status',
    width: 80,
    slots: { default: 'status' },
  },
  {
    title: 'pages.ai.mcpServer.versionLabel',
    field: 'version',
    width: 70,
    align: 'center',
  },
  {
    field: 'action',
    fixed: 'right',
    resizable: false,
    slots: { default: 'action' },
    title: 'pages.common.action',
    width: 230,
  },
];
