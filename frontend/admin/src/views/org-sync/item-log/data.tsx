import type { VxeGridProps } from 'vxe-table';

export const columns: VxeGridProps['columns'] = [
  {
    type: 'seq',
    title: 'pages.common.serial',
    width: 50,
    align: 'center',
  },
  {
    title: 'pages.system.orgSync.phase',
    field: 'phase',
    width: 120,
    align: 'center',
  },
  {
    title: 'pages.system.orgSync.action',
    field: 'action',
    width: 130,
    align: 'center',
  },
  {
    title: 'pages.system.orgSync.objectKey',
    field: 'objectKey',
    minWidth: 240,
    align: 'left',
    headerAlign: 'center',
  },
  {
    title: 'pages.system.orgSync.subjectName',
    field: 'subjectName',
    width: 140,
  },
  {
    title: 'pages.system.orgSync.message',
    field: 'message',
    minWidth: 260,
    align: 'left',
    headerAlign: 'center',
  },
  {
    title: 'pages.system.orgSync.result',
    field: 'result',
    width: 100,
    align: 'center',
    slots: {
      default: ({ row }) => (
        <a-tag color={row.result === 'Success' ? 'green' : 'red'}>
          {row.result}
        </a-tag>
      ),
    },
  },
];
