import type { FlowPrintTemplate } from '@/api/workflow/print/model';
import type { VxeGridProps } from 'vxe-table';

import { DictEnum } from '@/constants';
import { dateCell } from '@/utils';
import { renderDict } from '@/utils/render';

/** 模板引擎选项（与后端 PrintTemplateEngine 对齐） */
export const engineOptions = [
  { label: 'Word 模板（.docx）', value: 'WORD' },
  { label: 'HTML 模板（.html）', value: 'HTML' },
];

/** 启用状态选项 */
export const enabledOptions = [
  { label: '启用', value: 1 },
  { label: '停用', value: 0 },
];

/** 输出格式选项（DOCX 仅 Word 引擎，渲染弹窗内按引擎过滤） */
export const outputFormatOptions = [
  { label: 'PDF', value: 'PDF' },
  { label: 'DOCX', value: 'DOCX' },
];

/** 各引擎模板文件的扩展名与大小限制（与后端 FlowPrintTemplateRules 同口径） */
export const engineAcceptMap: Record<
  string,
  { accept: string; maxSize: number }
> = {
  WORD: { accept: '.docx', maxSize: 20 },
  HTML: { accept: '.html,.htm', maxSize: 2 },
};

export const columns: VxeGridProps['columns'] = [
  {
    type: 'checkbox',
    width: 45,
    align: 'center',
    resizable: false,
  },
  {
    title: '模板名称',
    field: 'name',
    align: 'left',
    headerAlign: 'center',
    minWidth: 180,
  },
  {
    title: '绑定表单',
    field: 'formName',
    align: 'left',
    headerAlign: 'center',
    minWidth: 220,
    slots: {
      default: ({ row }: { row: FlowPrintTemplate }) =>
        row.formName
          ? `${row.formName}${row.formCode ? ` (${row.formCode})` : ''}`
          : '-',
    },
  },
  {
    title: '表单版本',
    field: 'formVersion',
    width: 100,
    align: 'center',
    resizable: false,
    slots: {
      default: ({ row }: { row: FlowPrintTemplate }) =>
        row.formVersion ? `v${row.formVersion}` : '-',
    },
  },
  {
    title: '引擎',
    field: 'engine',
    width: 130,
    align: 'center',
    resizable: false,
    slots: {
      default: ({ row }) => renderDict(row.engine, DictEnum.WF_PRINT_ENGINE),
    },
  },
  {
    title: '状态',
    field: 'enabled',
    width: 90,
    align: 'center',
    resizable: false,
    slots: {
      default: ({ row }) =>
        renderDict(String(row.enabled), DictEnum.SYS_NORMAL_DISABLE),
    },
  },
  {
    title: '创建时间',
    field: 'createTime',
    width: 180,
    align: 'center',
    resizable: false,
    formatter: dateCell,
  },
  {
    field: 'action',
    fixed: 'right',
    slots: { default: 'action' },
    title: '操作',
    resizable: false,
    align: 'center',
    width: 'auto',
  },
];
