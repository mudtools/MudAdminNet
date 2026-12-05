import type { VxeGridProps } from 'vxe-table';

import { renderDict } from '@/utils/render';
import { dateCell, DictEnum } from '@mud/foundation';

export const columns: VxeGridProps['columns'] = [
  {
    type: 'checkbox',
    width: 45,
    align: 'center',
    resizable: false,
  },
  {
    type: 'seq',
    title: 'pages.common.serial',
    width: 50,
    align: 'center',
  },
  {
    title: 'pages.system.notice.title',
    field: 'noticeTitle',
    align: 'left',
    headerAlign: 'center',
    minWidth: 240,
    slots: {
      default: ({ row }) => {
        return (
          <div class="flex items-center gap-2">
            {renderDict(row.noticeType, DictEnum.SYS_NOTICE_TYPE)}
            <div
              class="overflow-hidden text-ellipsis whitespace-nowrap"
              title={row.noticeTitle}
            >
              {row.noticeTitle}
            </div>
          </div>
        );
      },
    },
  },
  {
    title: 'pages.common.status',
    field: 'status',
    resizable: false,
    align: 'center',
    width: 80,
    slots: {
      default: ({ row }) => {
        return renderDict(row.status, DictEnum.SYS_NOTICE_STATUS);
      },
    },
  },
  {
    title: 'pages.system.notice.publisher',
    field: 'createByName',
    width: 150,
    resizable: false,
  },
  {
    field: 'createTime',
    title: 'pages.system.notice.publishTime',
    width: 160,
    align: 'center',
    resizable: false,
    formatter: dateCell,
  },
  {
    field: 'action',
    fixed: 'right',
    slots: { default: 'action' },
    title: 'pages.common.action',
    resizable: false,
    align: 'center',
    width: 'auto',
  },
];
