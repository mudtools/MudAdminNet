import type { Recordable } from '@/types';
import type { VxeGridProps } from 'vxe-table';

import { $t } from '@/locales';
import { Checkbox, Input, Select } from 'antdv-next';

const JavaTypes: string[] = [
  'Long',
  'String',
  'Integer',
  'Double',
  'BigDecimal',
  'Date',
  'Boolean',
  'LocalDate',
  'LocalDateTime',
];

const queryTypeOptions = [
  { label: '=', value: 'EQ' },
  { label: '!=', value: 'NE' },
  { label: '>', value: 'GT' },
  { label: '>=', value: 'GE' },
  { label: '<', value: 'LT' },
  { label: '<=', value: 'LE' },
  { label: 'LIKE', value: 'LIKE' },
  { label: 'BETWEEN', value: 'BETWEEN' },
];

const componentsOptions = [
  { label: 'pages.tool.gen.compInput', value: 'input' },
  { label: 'pages.tool.gen.compInputNumber', value: 'inputNumber' },
  { label: 'pages.tool.gen.compTextarea', value: 'textarea' },
  { label: 'pages.tool.gen.compSelect', value: 'select' },
  { label: 'pages.tool.gen.compRadio', value: 'radio' },
  { label: 'pages.tool.gen.compCheckbox', value: 'checkbox' },
  { label: 'pages.tool.gen.compSwitch', value: 'switch' },
  { label: 'pages.tool.gen.compDatetime', value: 'datetime' },
  { label: 'pages.tool.gen.compImageUpload', value: 'imageUpload' },
  { label: 'pages.tool.gen.compFileUpload', value: 'fileUpload' },
  { label: 'pages.tool.gen.compEditor', value: 'editor' },
];

function supportsDictHtmlType(htmlType?: string) {
  return ['checkbox', 'radio', 'select', 'switch'].includes(htmlType ?? '');
}

function renderBooleanTag(row: Recordable<any>, field: string) {
  const value = row[field] ? $t('pages.tool.gen.yes') : $t('pages.tool.gen.no');
  const className = row[field] ? 'text-green-500' : 'text-red-500';
  return <span class={className}>{value}</span>;
}

function renderBooleanCheckbox(row: Recordable<any>, field: string) {
  return <Checkbox v-model:checked={row[field]}></Checkbox>;
}

export const validRules: VxeGridProps['editRules'] = {
  columnComment: [
    { required: true, message: $t('pages.tool.gen.pleaseInput') },
  ],
  javaField: [{ required: true, message: $t('pages.tool.gen.pleaseInput') }],
};

// 内部依赖的字典从外部通过函数传入
export const vxeTableColumns: (
  dictOptions: { label: string; value: string }[],
) => VxeGridProps['columns'] = (dictOptions) => [
  {
    title: 'pages.common.serial',
    type: 'seq',
    fixed: 'left',
    width: '50',
    align: 'center',
  },
  {
    title: 'pages.tool.gen.columnName',
    field: 'columnName',
    showOverflow: 'tooltip',
    fixed: 'left',
    minWidth: 150,
    headerAlign: 'center',
    align: 'left',
  },
  {
    title: 'pages.tool.gen.columnComment',
    field: 'columnComment',
    minWidth: 140,
    headerAlign: 'center',
    align: 'left',
    slots: {
      edit: ({ row }) => {
        return <Input v-model:value={row.columnComment}></Input>;
      },
    },
    editRender: {},
  },
  {
    title: 'pages.tool.gen.columnType',
    field: 'columnType',
    minWidth: 120,
    headerAlign: 'center',
    align: 'left',
    showOverflow: 'tooltip',
  },
  {
    title: 'pages.tool.gen.javaField',
    field: 'javaField',
    minWidth: 120,
    headerAlign: 'center',
    align: 'left',
    showOverflow: 'tooltip',
    slots: {
      edit: ({ row }) => {
        return <Input v-model:value={row.javaField}></Input>;
      },
    },
    editRender: {},
  },
  {
    title: 'pages.tool.gen.javaType',
    field: 'javaType',
    minWidth: 130,
    headerAlign: 'center',
    align: 'left',
    slots: {
      edit: ({ row }) => {
        const javaTypeOptions = JavaTypes.map((type) => ({
          label: type,
          value: type,
        }));
        return (
          <Select
            class="w-full"
            getPopupContainer={() => document.body}
            options={javaTypeOptions}
            v-model:value={row.javaType}
          ></Select>
        );
      },
    },
    editRender: {},
  },
  {
    title: 'pages.tool.gen.insert',
    field: 'insert',
    minWidth: 80,
    showOverflow: 'tooltip',
    align: 'center',
    slots: {
      default: ({ row }) => {
        return renderBooleanTag(row, 'insert');
      },
      edit: ({ row }) => {
        return renderBooleanCheckbox(row, 'insert');
      },
    },
    editRender: {},
  },
  {
    title: 'pages.common.edit',
    field: 'edit',
    showOverflow: 'tooltip',
    align: 'center',
    minWidth: 80,
    slots: {
      default: ({ row }) => {
        return renderBooleanTag(row, 'edit');
      },
      edit: ({ row }) => {
        return renderBooleanCheckbox(row, 'edit');
      },
    },
    editRender: {},
  },
  {
    title: 'pages.tool.gen.list',
    field: 'list',
    showOverflow: 'tooltip',
    align: 'center',
    minWidth: 80,
    slots: {
      default: ({ row }) => {
        return renderBooleanTag(row, 'list');
      },
      edit: ({ row }) => {
        return renderBooleanCheckbox(row, 'list');
      },
    },
    editRender: {},
  },
  {
    title: 'pages.tool.gen.query',
    field: 'query',
    showOverflow: 'tooltip',
    align: 'center',
    minWidth: 80,
    slots: {
      default: ({ row }) => {
        return renderBooleanTag(row, 'query');
      },
      edit: ({ row }) => {
        return renderBooleanCheckbox(row, 'query');
      },
    },
    editRender: {},
  },
  {
    title: 'pages.tool.gen.queryType',
    field: 'queryType',
    showOverflow: 'tooltip',
    align: 'center',
    width: 120,
    slots: {
      default: ({ row }) => {
        const queryType = row.queryType;
        const found = queryTypeOptions.find((item) => item.value === queryType);
        if (found) {
          return found.label;
        }
        return queryType;
      },
      edit: ({ row }) => {
        return (
          <Select
            class="w-full"
            getPopupContainer={() => document.body}
            options={queryTypeOptions}
            v-model:value={row.queryType}
          ></Select>
        );
      },
    },
    editRender: {},
  },
  {
    title: 'pages.tool.gen.required',
    field: 'required',
    showOverflow: 'tooltip',
    align: 'center',
    minWidth: 80,
    slots: {
      default: ({ row }) => {
        return renderBooleanTag(row, 'required');
      },
      edit: ({ row }) => {
        return renderBooleanCheckbox(row, 'required');
      },
    },
    editRender: {},
  },
  {
    title: 'pages.tool.gen.htmlType',
    field: 'htmlType',
    showOverflow: 'tooltip',
    width: 120,
    align: 'center',
    slots: {
      default: ({ row }) => {
        const htmlType = row.htmlType;
        const found = componentsOptions.find((item) => item.value === htmlType);
        if (found) {
          return $t(found.label);
        }
        return htmlType;
      },
      edit: ({ row }) => {
        const onChange = () => {
          if (!supportsDictHtmlType(row.htmlType)) {
            row.dictType = '';
          }
        };
        return (
          <Select
            class="w-full"
            getPopupContainer={() => document.body}
            onChange={onChange}
            options={componentsOptions.map((option) => ({
              ...option,
              label: $t(option.label),
            }))}
            v-model:value={row.htmlType}
          ></Select>
        );
      },
    },
    editRender: {},
  },
  {
    title: 'pages.tool.gen.dictType',
    field: 'dictType',
    showOverflow: 'tooltip',
    minWidth: 160,
    align: 'center',
    titlePrefix: {
      message: $t('pages.tool.gen.dictTypeTip'),
    },
    slots: {
      default: ({ row }) => {
        const dictType = row.dictType;
        const found = dictOptions.find((item) => item.value === dictType);
        if (found) {
          return found.label;
        }
        return dictType;
      },
      edit: ({ row }) => {
        // 清除的回调 需要设置为空字符串 否则不会提交
        const onDeselect = () => {
          row.dictType = '';
        };
        const disabled = !supportsDictHtmlType(row.htmlType);
        return (
          <Select
            allowClear={true}
            class="w-full"
            disabled={disabled}
            getPopupContainer={() => document.body}
            onDeselect={onDeselect}
            options={dictOptions}
            placeholder={$t('pages.tool.gen.dictTypePlaceholder')}
            v-model:value={row.dictType}
          ></Select>
        );
      },
    },
    editRender: {},
  },
];
