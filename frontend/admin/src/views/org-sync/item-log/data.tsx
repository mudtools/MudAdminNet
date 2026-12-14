import type { VxeGridProps } from 'vxe-table';

import { $t } from '@/locales';

// item_log.result 取 ok / warn / fail（后端 OrgSyncItemLog），不是布尔或 Success
const RESULT_META: Record<string, { color: string; key: string }> = {
  ok: { color: 'green', key: 'pages.system.orgSync.resultOk' },
  warn: { color: 'orange', key: 'pages.system.orgSync.resultWarn' },
  fail: { color: 'red', key: 'pages.system.orgSync.resultFail' },
};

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
      default: ({ row }) => {
        const meta = RESULT_META[row.result];
        return (
          <a-tag color={meta?.color ?? 'default'}>
            {meta ? $t(meta.key) : row.result}
          </a-tag>
        );
      },
    },
  },
];
