/**
 * 设计器扩展：在线表单的自定义控件（人员/部门/字典/金额）。
 *
 * - 拖拽面板项与运行期组件类型名同源；类型白名单见 docs/contracts/workflow-form-controls.json，
 *   保存期由后端 WorkflowFormRuleValidator 复核，前端 rule-schema 同清单校验。
 * - 画布使用轻量预览组件，不请求真实数据；预览表单（运行时）走 form-runtime 注册的运行期组件。
 */
import type { Component } from 'vue';

import { defineComponent, h, reactive } from 'vue';

import { billRuleOptions } from '@/api/system/bill-rule';
import { flowFormOptionSources } from '@/api/workflow/form';
import { Button, Input, Select, Upload } from 'antdv-next';

import {
  BillCodeField,
  DictSelect,
  HandlerSelect,
  RemoteSelect,
  UploadField,
} from '../../components/form-controls';

interface DragRule {
  icon: string;
  input: boolean;
  label: string;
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
          { default: () => h(Button, { disabled: true }, () => '选择文件') },
        );
    },
  });
}

/** 画布预览：禁用态空选择器，不发请求、不响应交互 */
function createPreview(placeholder: string) {
  return defineComponent({
    name: 'FormControlPreview',
    setup() {
      return () =>
        h(Select, {
          disabled: true,
          options: [],
          placeholder,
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
      return () => h(Input, { disabled: true, placeholder: '提交后自动生成' });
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
  label: string;
  name: string;
  placeholder: string;
  title: string;
}): DragRule {
  return {
    menu: 'main',
    icon: options.icon,
    label: options.label,
    name: options.name,
    input: true,
    validate: ['string', 'array'],
    rule: () => ({
      type: options.name,
      field: nextField(options.name),
      title: options.title,
      info: '',
      $required: false,
      props: {
        handlerType: options.handlerType,
        multiple: false,
        placeholder: options.placeholder,
      },
    }),
    props: () => [
      { type: 'switch', field: 'multiple', title: '允许多选' },
      { type: 'switch', field: 'disabled', title: '禁用' },
      { type: 'input', field: 'placeholder', title: '占位提示' },
    ],
  };
}

const dragRules: DragRule[] = [
  handlerDragRule({
    handlerType: '用户',
    icon: 'icon-person',
    label: '人员选择',
    name: 'userSelect',
    placeholder: '请选择人员',
    title: '人员',
  }),
  handlerDragRule({
    handlerType: '部门',
    icon: 'icon-group',
    label: '部门选择',
    name: 'deptSelect',
    placeholder: '请选择部门',
    title: '部门',
  }),
  {
    menu: 'main',
    icon: 'icon-data-select',
    label: '字典选择',
    name: 'dictSelect',
    input: true,
    validate: ['string', 'array'],
    rule: () => ({
      type: 'dictSelect',
      field: nextField('dict'),
      title: '字典',
      info: '',
      $required: false,
      props: { dictType: '', multiple: false, placeholder: '请选择' },
    }),
    props: () => [
      {
        type: 'input',
        field: 'dictType',
        title: '字典类型',
        info: '字典管理中的字典类型编码',
      },
      { type: 'switch', field: 'multiple', title: '允许多选' },
      { type: 'switch', field: 'disabled', title: '禁用' },
      { type: 'input', field: 'placeholder', title: '占位提示' },
    ],
  },
  {
    // 受控远程数据源：只允许后台登记的 sourceKey，不接受任意 URL/请求头
    menu: 'main',
    icon: 'icon-data-select',
    label: '远程选择',
    name: 'remoteSelect',
    input: true,
    validate: ['string'],
    rule: () => ({
      type: 'remoteSelect',
      field: nextField('remote'),
      title: '远程选择',
      info: '',
      $required: false,
      props: { sourceKey: '', placeholder: '请选择' },
    }),
    props: () => [
      {
        type: 'select',
        field: 'sourceKey',
        title: '数据源',
        info: '仅可选择服务端已登记的表单数据源',
        options: remoteOptionCache,
        props: {
          allowClear: true,
          showSearch: true,
          placeholder: '请选择数据源',
        },
      },
      { type: 'switch', field: 'clearable', title: '允许清空' },
      { type: 'switch', field: 'disabled', title: '禁用' },
      { type: 'input', field: 'placeholder', title: '占位提示' },
    ],
  },
  {
    // 受控附件上传：内置 upload 面板项已隐藏（默认规则含 onSuccess 脚本串），
    // 这里提供清洗后的替代项，属性只保留 multiple/maxCount/accept/disabled
    menu: 'main',
    icon: 'icon-upload',
    label: '附件上传',
    name: 'uploadAttachment',
    input: true,
    validate: ['array'],
    rule: () => ({
      type: 'upload',
      field: nextField('file'),
      title: '附件',
      info: '',
      $required: false,
      props: { multiple: true, maxCount: 5, accept: '', disabled: false },
    }),
    props: () => [
      { type: 'switch', field: 'multiple', title: '允许多文件' },
      {
        type: 'inputNumber',
        field: 'maxCount',
        title: '最多文件数',
        props: { min: 1, max: 20, precision: 0 },
      },
      {
        type: 'input',
        field: 'accept',
        title: '文件类型',
        info: '如 .pdf,.png；留空不限制',
      },
      { type: 'switch', field: 'disabled', title: '禁用' },
    ],
  },
  {
    // 单据编号：值由服务端取号生成并覆盖，设计器只选规则编码，不允许配置数据源
    menu: 'main',
    icon: 'icon-hash',
    label: '单据编号',
    name: 'billCode',
    input: true,
    validate: ['string'],
    rule: () => ({
      type: 'billCode',
      field: nextField('billNo'),
      title: '单据编号',
      info: '',
      $required: false,
      props: { ruleCode: '', placeholder: '提交后自动生成', disabled: true },
    }),
    props: () => [
      {
        type: 'select',
        field: 'ruleCode',
        title: '编码规则',
        info: '规则维护在「系统管理 > 单据规则」；草稿可暂不选择，发布前必须可用',
        options: billRuleOptionCache,
        props: { allowClear: true, placeholder: '请选择编码规则' },
      },
      { type: 'input', field: 'placeholder', title: '占位提示' },
    ],
  },
  {
    // 金额复用数字控件的类型（无需新增后端类型），面板项只预置精度/货币符号等业务属性
    menu: 'main',
    icon: 'icon-number',
    label: '金额',
    name: 'amount',
    input: true,
    validate: ['number'],
    rule: () => ({
      type: 'inputNumber',
      field: nextField('amount'),
      title: '金额',
      info: '',
      $required: false,
      props: {
        precision: 2,
        min: 0,
        prefix: '¥',
        placeholder: '请输入金额',
        style: { width: '100%' },
      },
    }),
    props: () => [
      { type: 'switch', field: 'disabled', title: '禁用' },
      { type: 'input', field: 'placeholder', title: '占位提示' },
    ],
  },
];

/** 注册自定义控件（需在 FcDesigner 渲染前调用一次） */
export function installDesignerControls(designer: DesignerInstance) {
  designer.component('userSelect', HandlerSelect, createPreview('人员选择'));
  designer.component('deptSelect', HandlerSelect, createPreview('部门选择'));
  designer.component('dictSelect', DictSelect, createPreview('字典选择'));
  designer.component('remoteSelect', RemoteSelect, createPreview('远程选择'));
  designer.component('upload', UploadField, createUploadPreview());
  designer.component('billCode', BillCodeField, createBillCodePreview());
  designer.addDragRule(dragRules);
  void Promise.all([loadBillRuleOptions(), loadRemoteOptionSources()]);
}
