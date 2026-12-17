/**
 * 设计器扩展：在线表单的自定义控件（人员/部门/字典/金额）。
 *
 * - 拖拽面板项与运行期组件类型名同源；类型白名单见 docs/contracts/workflow-form-controls.json，
 *   保存期由后端 WorkflowFormRuleValidator 复核，前端 @mud/workflow/core 的 form-schema 同清单校验。
 * - 画布使用轻量预览组件，不请求真实数据；预览表单（运行时）走 form-runtime 注册的运行期组件。
 */
import type { Component } from 'vue';

import { defineComponent, h, reactive } from 'vue';

import { billRuleOptions } from '@/api/system/bill-rule';
import { flowFormOptionSources } from '@/api/workflow/form';
import { $t } from '@/locales';
import {
  BillCodeField,
  DictSelect,
  HandlerSelect,
  RemoteSelect,
  UploadField,
} from '@mud/workflow/views/start';
import { Button, Input, Select, Upload } from 'antdv-next';

interface DragRule {
  icon: string;
  input: boolean;
  labelKey: string;
  menu: string;
  name: string;
  props: () => any[];
  rule: () => Record<string, unknown>;
  validate: string[];
}

interface DesignerInstance {
  addDragRule: (rules: any[]) => void;
  component: (name: string, component: Component, preview?: Component) => void;
}

let fieldSequence = 0;

/** 生成唯一字段名（后端允许字母/数字/下划线，且以字母开头） */
function nextField(prefix: string) {
  fieldSequence += 1;
  return `${prefix}${Date.now().toString(36)}${fieldSequence}`;
}

/** 画布预览：禁用态上传按钮，不实际传输文件 */
function createUploadPreview() {
  return defineComponent({
    name: 'UploadPreview',
    setup() {
      return () =>
        h(
          Upload,
          { disabled: true, fileList: [] },
          {
            default: () =>
              h(Button, { disabled: true }, () =>
                $t('pages.workflow.form.designer.selectFile'),
              ),
          },
        );
    },
  });
}

/** 画布预览：禁用态空选择器，不发请求、不响应交互 */
function createPreview(placeholderKey: string) {
  return defineComponent({
    name: 'FormControlPreview',
    setup() {
      return () =>
        h(Select, {
          disabled: true,
          options: [],
          placeholder: $t(placeholderKey),
          style: { width: '100%' },
        });
    },
  });
}

/** 画布预览：只读单号输入框，不请求、不可编辑 */
function createBillCodePreview() {
  return defineComponent({
    name: 'BillCodePreview',
    setup() {
      return () =>
        h(Input, {
          disabled: true,
          placeholder: $t('pages.workflow.form.designer.billCodePlaceholder'),
        });
    },
  });
}

/** 编码规则下拉缓存：设计器面板打开前预取一次，失败（未登录/无权限）忽略 */
const billRuleOptionCache: { label: string; value: string }[] = [];
const remoteOptionCache = reactive<{ label: string; value: string }[]>([]);

async function loadRemoteOptionSources() {
  try {
    const sources = await flowFormOptionSources();
    remoteOptionCache.splice(
      0,
      remoteOptionCache.length,
      ...(sources ?? [])
        .filter((item) => item.sourceKey)
        .map((item) => ({ label: item.sourceKey, value: item.sourceKey })),
    );
  } catch {
    // 数据源不可用时不阻断设计器，运行期仍会校验登记状态
  }
}

async function loadBillRuleOptions() {
  try {
    const options = await billRuleOptions();
    billRuleOptionCache.splice(
      0,
      billRuleOptionCache.length,
      ...(options ?? [])
        .filter((item) => item.status === '0' && item.ruleCode)
        .map((item) => ({
          label: `${item.ruleName ?? item.ruleCode} (${item.ruleCode})`,
          value: String(item.ruleCode),
        })),
    );
  } catch {
    // 设计器不因规则加载失败而中断；保存/发布仍由服务端校验
  }
}

function handlerDragRule(options: {
  handlerType: string;
  icon: string;
  labelKey: string;
  name: string;
  placeholderKey: string;
  titleKey: string;
}): DragRule {
  return {
    menu: 'main',
    icon: options.icon,
    labelKey: options.labelKey,
    name: options.name,
    input: true,
    validate: ['string', 'array'],
    rule: () => ({
      type: options.name,
      field: nextField(options.name),
      title: $t(options.titleKey),
      info: '',
      $required: false,
      props: {
        handlerType: options.handlerType,
        multiple: false,
        placeholder: $t(options.placeholderKey),
      },
    }),
    props: () => [
      {
        type: 'switch',
        field: 'multiple',
        title: $t('pages.workflow.form.designer.propMultiple'),
      },
      {
        type: 'switch',
        field: 'disabled',
        title: $t('pages.common.disable'),
      },
      {
        type: 'input',
        field: 'placeholder',
        title: $t('pages.workflow.form.designer.propPlaceholder'),
      },
    ],
  };
}

const dragRules: DragRule[] = [
  handlerDragRule({
    // i18n-ignore：handlerType 是引擎契约值，必须保持中文
    handlerType: '用户',
    icon: 'icon-person',
    labelKey: 'pages.workflow.form.designer.labelUserSelect',
    name: 'userSelect',
    placeholderKey: 'pages.workflow.form.designer.placeholderUser',
    titleKey: 'pages.workflow.form.designer.titleUser',
  }),
  handlerDragRule({
    // i18n-ignore：handlerType 是引擎契约值，必须保持中文
    handlerType: '部门',
    icon: 'icon-group',
    labelKey: 'pages.workflow.form.designer.labelDeptSelect',
    name: 'deptSelect',
    placeholderKey: 'pages.workflow.form.designer.placeholderDept',
    titleKey: 'pages.workflow.form.designer.titleDept',
  }),
  {
    menu: 'main',
    icon: 'icon-data-select',
    labelKey: 'pages.workflow.form.designer.labelDictSelect',
    name: 'dictSelect',
    input: true,
    validate: ['string', 'array'],
    rule: () => ({
      type: 'dictSelect',
      field: nextField('dict'),
      title: $t('pages.workflow.form.designer.titleDict'),
      info: '',
      $required: false,
      props: {
        dictType: '',
        multiple: false,
        placeholder: $t('pages.workflow.form.designer.placeholderCommon'),
      },
    }),
    props: () => [
      {
        type: 'input',
        field: 'dictType',
        title: $t('pages.workflow.form.designer.propDictType'),
        info: $t('pages.workflow.form.designer.propDictTypeInfo'),
      },
      {
        type: 'switch',
        field: 'multiple',
        title: $t('pages.workflow.form.designer.propMultiple'),
      },
      {
        type: 'switch',
        field: 'disabled',
        title: $t('pages.common.disable'),
      },
      {
        type: 'input',
        field: 'placeholder',
        title: $t('pages.workflow.form.designer.propPlaceholder'),
      },
    ],
  },
  {
    // 受控远程数据源：只允许后台登记的 sourceKey，不接受任意 URL/请求头
    menu: 'main',
    icon: 'icon-data-select',
    labelKey: 'pages.workflow.form.designer.labelRemoteSelect',
    name: 'remoteSelect',
    input: true,
    validate: ['string'],
    rule: () => ({
      type: 'remoteSelect',
      field: nextField('remote'),
      title: $t('pages.workflow.form.designer.titleRemote'),
      info: '',
      $required: false,
      props: {
        sourceKey: '',
        placeholder: $t('pages.workflow.form.designer.placeholderCommon'),
      },
    }),
    props: () => [
      {
        type: 'select',
        field: 'sourceKey',
        title: $t('pages.workflow.form.designer.propDataSource'),
        info: $t('pages.workflow.form.designer.propDataSourceInfo'),
        options: remoteOptionCache,
        props: {
          allowClear: true,
          showSearch: true,
          placeholder: $t('pages.workflow.form.designer.propSelectDataSource'),
        },
      },
      {
        type: 'switch',
        field: 'clearable',
        title: $t('pages.workflow.form.designer.propClearable'),
      },
      {
        type: 'switch',
        field: 'disabled',
        title: $t('pages.common.disable'),
      },
      {
        type: 'input',
        field: 'placeholder',
        title: $t('pages.workflow.form.designer.propPlaceholder'),
      },
    ],
  },
  {
    // 受控附件上传：内置 upload 面板项已隐藏（默认规则含 onSuccess 脚本串），
    // 这里提供清洗后的替代项，属性只保留 multiple/maxCount/accept/disabled
    menu: 'main',
    icon: 'icon-upload',
    labelKey: 'pages.workflow.form.designer.labelUpload',
    name: 'uploadAttachment',
    input: true,
    validate: ['array'],
    rule: () => ({
      type: 'upload',
      field: nextField('file'),
      title: $t('pages.workflow.form.designer.titleAttachment'),
      info: '',
      $required: false,
      props: { multiple: true, maxCount: 5, accept: '', disabled: false },
    }),
    props: () => [
      {
        type: 'switch',
        field: 'multiple',
        title: $t('pages.workflow.form.designer.propMultipleFiles'),
      },
      {
        type: 'inputNumber',
        field: 'maxCount',
        title: $t('pages.workflow.form.designer.propMaxCount'),
        props: { min: 1, max: 20, precision: 0 },
      },
      {
        type: 'input',
        field: 'accept',
        title: $t('pages.workflow.form.designer.propFileType'),
        info: $t('pages.workflow.form.designer.propFileTypeInfo'),
      },
      {
        type: 'switch',
        field: 'disabled',
        title: $t('pages.common.disable'),
      },
    ],
  },
  {
    // 单据编号：值由服务端取号生成并覆盖，设计器只选规则编码，不允许配置数据源
    menu: 'main',
    icon: 'icon-hash',
    labelKey: 'pages.workflow.form.designer.labelBillCode',
    name: 'billCode',
    input: true,
    validate: ['string'],
    rule: () => ({
      type: 'billCode',
      field: nextField('billNo'),
      title: $t('pages.workflow.form.designer.titleBillCode'),
      info: '',
      $required: false,
      props: {
        ruleCode: '',
        placeholder: $t('pages.workflow.form.designer.billCodePlaceholder'),
        disabled: true,
      },
    }),
    props: () => [
      {
        type: 'select',
        field: 'ruleCode',
        title: $t('pages.workflow.form.designer.propRuleCode'),
        info: $t('pages.workflow.form.designer.propRuleCodeInfo'),
        options: billRuleOptionCache,
        props: {
          allowClear: true,
          placeholder: $t('pages.workflow.form.designer.propSelectRuleCode'),
        },
      },
      {
        type: 'input',
        field: 'placeholder',
        title: $t('pages.workflow.form.designer.propPlaceholder'),
      },
    ],
  },
  {
    // 金额复用数字控件的类型（无需新增后端类型），面板项只预置精度/货币符号等业务属性
    menu: 'main',
    icon: 'icon-number',
    labelKey: 'pages.workflow.form.designer.labelAmount',
    name: 'amount',
    input: true,
    validate: ['number'],
    rule: () => ({
      type: 'inputNumber',
      field: nextField('amount'),
      title: $t('pages.workflow.form.designer.titleAmount'),
      info: '',
      $required: false,
      props: {
        precision: 2,
        min: 0,
        prefix: '¥',
        placeholder: $t('pages.workflow.form.designer.amountPlaceholder'),
        style: { width: '100%' },
      },
    }),
    props: () => [
      {
        type: 'switch',
        field: 'disabled',
        title: $t('pages.common.disable'),
      },
      {
        type: 'input',
        field: 'placeholder',
        title: $t('pages.workflow.form.designer.propPlaceholder'),
      },
    ],
  },
];

/** 注册自定义控件（需在 FcDesigner 渲染前调用一次） */
export function installDesignerControls(designer: DesignerInstance) {
  designer.component(
    'userSelect',
    HandlerSelect,
    createPreview('pages.workflow.form.designer.previewUser'),
  );
  designer.component(
    'deptSelect',
    HandlerSelect,
    createPreview('pages.workflow.form.designer.previewDept'),
  );
  designer.component(
    'dictSelect',
    DictSelect,
    createPreview('pages.workflow.form.designer.previewDict'),
  );
  designer.component(
    'remoteSelect',
    RemoteSelect,
    createPreview('pages.workflow.form.designer.previewRemote'),
  );
  designer.component('upload', UploadField, createUploadPreview());
  designer.component('billCode', BillCodeField, createBillCodePreview());
  designer.addDragRule(
    dragRules.map((rule) => ({
      ...rule,
      label: $t(rule.labelKey),
    })),
  );
  void Promise.all([loadBillRuleOptions(), loadRemoteOptionSources()]);
}
