import type { VxeGridProps } from 'vxe-table';

import { dateCell } from '@mud/foundation';

export const columns: VxeGridProps['columns'] = [
  {
    type: 'checkbox',
    width: 45,
    align: 'center',
    resizable: false,
  },
  {
    field: 'tableName',
    title: 'pages.tool.gen.tableName',
    headerAlign: 'center',
    align: 'left',
    minWidth: 180,
    showOverflow: true,
  },
  {
    field: 'className',
    title: 'pages.tool.gen.className',
    headerAlign: 'center',
    align: 'left',
    minWidth: 180,
    showOverflow: true,
  },
  {
    field: 'tableComment',
    title: 'pages.tool.gen.tableComment',
    headerAlign: 'center',
    align: 'left',
    minWidth: 210,
    showOverflow: true,
  },
  {
    field: 'createTime',
    title: 'pages.common.createTime',
    width: 200,
    align: 'center',
    resizable: false,
    formatter: dateCell,
  },
  {
    field: 'updateTime',
    title: 'pages.tool.gen.updateTime',
    width: 200,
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

export const iconMap = [
  {
    key: 'java',
    value: <span class="icon-[fluent--document-java-20-regular] size-5"></span>,
  },
  { key: 'xml', value: <span class="icon-[bi--filetype-xml] size-5"></span> },
  { key: 'sql', value: <span class="icon-[ph--file-sql] size-5"></span> },
  { key: 'ts', value: <span class="icon-[ph--file-ts] size-5"></span> },
  { key: 'vue', value: <span class="icon-[ph--file-vue] size-5"></span> },
  {
    key: 'folder',
    value: <span class="icon-[tdesign--folder-open-1] size-5"></span>,
  },
];

export const defaultFileIcon = (
  <span class="icon-[tdesign--file-code-1] size-5"></span>
);
export const defaultFolderIcon = (
  <span class="icon-[tdesign--folder-open-1] size-5"></span>
);
