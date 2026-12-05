import type { FlowPrintTemplate } from '@/api/workflow/print/model';
import type { VxeGridProps } from 'vxe-table';

import { renderDict } from '@/utils/render';
import { dateCell, DictEnum } from '@mud/foundation';

/** 模板引擎选项（与后端 PrintTemplateEngine 对齐） */
export const engineOptions = [
  { label: 'pages.workflow.print.engineOptions.word', value: 'WORD' },
  { label: 'pages.workflow.print.engineOptions.html', value: 'HTML' },
];

/** 启用状态选项 */
export const enabledOptions = [
  { label: 'pages.common.enable', value: 1 },
  { label: 'pages.common.disable', value: 0 },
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
    title: 'pages.workflow.print.templateName',
    field: 'name',
    align: 'left',
    headerAlign: 'center',
    minWidth: 180,
  },
  {
    title: 'pages.workflow.print.boundForm',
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
    title: 'pages.workflow.print.formVersion',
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
    title: 'pages.workflow.print.engine',
    field: 'engine',
    width: 130,
    align: 'center',
    resizable: false,
    slots: {
      default: ({ row }) => renderDict(row.engine, DictEnum.WF_PRINT_ENGINE),
    },
  },
  {
    title: 'pages.common.status',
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
    title: 'pages.common.createTime',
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
    title: 'pages.common.action',
    resizable: false,
    align: 'center',
    width: 'auto',
  },
];
